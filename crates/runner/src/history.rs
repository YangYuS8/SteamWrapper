use serde::Serialize;
use std::{
    collections::BTreeSet,
    fs, io,
    path::{Path, PathBuf},
    sync::mpsc::{self, Receiver, Sender},
    thread,
    time::{Duration, Instant, SystemTime, UNIX_EPOCH},
};
pub fn directory() -> PathBuf {
    if std::env::var_os("STEAMWRAPPER_E2E_ROOT").is_some() {
        return steamwrapper_core::app_data_dir().join("sessions");
    }
    std::env::var_os("STEAMWRAPPER_HISTORY_DIR")
        .map(PathBuf::from)
        .filter(|p| p.is_absolute())
        .unwrap_or_else(|| steamwrapper_core::app_data_dir().join("sessions"))
}

pub enum Event {
    Enter(u32),
    Leave(u32),
    Finish,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct Record {
    app_id: String,
    name: String,
    profile: String,
    target: PathBuf,
    start: u64,
    last: u64,
    finished: bool,
    processes: BTreeSet<u32>,
    process_names: std::collections::BTreeMap<u32, String>,
    active: BTreeSet<u32>,
}

pub struct History {
    pub events: Sender<Event>,
    writer: thread::JoinHandle<io::Result<()>>,
}

impl History {
    pub fn start(
        root: &Path,
        app_id: &str,
        key: &str,
        name: &str,
        target: PathBuf,
    ) -> io::Result<Self> {
        fs::create_dir_all(root)?;
        let clock = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap_or_default();
        let start = clock.as_millis() as u64;
        let id = format!("{}-{}", clock.as_nanos(), std::process::id());
        let path = root.join(format!("{id}.json"));
        let record = Record {
            app_id: app_id.to_owned(),
            profile: key.to_owned(),
            name: name.to_owned(),
            target,
            start,
            last: start,
            finished: false,
            processes: BTreeSet::new(),
            process_names: Default::default(),
            active: BTreeSet::new(),
        };
        // One writer owns a unique session, independent of all other games and readers.
        let staging = path.with_extension("tmp");
        let writer_file = fs::File::create_new(&staging)?;
        writer_file.try_lock()?;
        let (events, receiver) = mpsc::channel();
        let writer = thread::Builder::new()
            .name("play-history".into())
            .spawn(move || record.write_events(&path, &staging, writer_file, receiver))?;
        Ok(Self { events, writer })
    }

    pub fn finish(self) -> io::Result<()> {
        let _ = self.events.send(Event::Finish);
        self.writer
            .join()
            .map_err(|_| io::Error::other("session writer stopped"))?
    }
}

impl Record {
    fn write_events(
        mut self,
        path: &Path,
        staging: &Path,
        initial: fs::File,
        events: Receiver<Event>,
    ) -> io::Result<()> {
        let started = Instant::now();
        let mut file = initial;
        let mut launched = false;
        let mut system = sysinfo::System::new();
        loop {
            match events.recv_timeout(Duration::from_secs(4)) {
                Ok(Event::Enter(pid)) => {
                    launched = true;
                    if self.processes.len() < 512 {
                        if self.processes.insert(pid) {
                            let id = sysinfo::Pid::from_u32(pid);
                            system.refresh_processes(sysinfo::ProcessesToUpdate::Some(&[id]), true);
                            if let Some(process) = system.process(id) {
                                self.process_names.insert(
                                    pid,
                                    process.name().to_string_lossy().chars().take(64).collect(),
                                );
                            }
                        }
                        self.active.insert(pid);
                    }
                }
                Ok(Event::Leave(pid)) => {
                    self.active.remove(&pid);
                }
                Ok(Event::Finish) | Err(mpsc::RecvTimeoutError::Disconnected) => {
                    self.finished = true;
                    self.active.clear();
                }
                Err(mpsc::RecvTimeoutError::Timeout) => {}
            }
            if launched {
                self.last = self.start + started.elapsed().as_millis() as u64;
                serde_json::to_writer(&file, &self)?;
                file.sync_all()?;
                drop(file);
                fs::rename(staging, path)?;
                if self.finished {
                    return Ok(());
                }
                file = fs::File::create_new(staging)?;
            } else if self.finished {
                drop(file);
                return fs::remove_file(staging);
            }
        }
    }
}
