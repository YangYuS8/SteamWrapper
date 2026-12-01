use anyhow::{bail, Context};
use std::{
    collections::HashSet,
    ffi::OsStr,
    process::{Command, ExitStatus},
    thread,
    time::{Duration, Instant},
};
use steamwrapper_core::{Profile, WaitMode};
use sysinfo::{ProcessesToUpdate, System};

const PROCESS_NAME_POLL_INTERVAL: Duration = Duration::from_millis(100);
const PROCESS_NAME_DISCOVERY_TIMEOUT: Duration = Duration::from_secs(30);
const PROCESS_NAME_EXIT_GRACE: Duration = Duration::from_millis(500);
const PROCESS_NAME_MAX_WAIT: Duration = Duration::from_secs(24 * 60 * 60);

type Observer<'a> = Option<&'a std::sync::mpsc::Sender<crate::history::Event>>;
fn enter(events: Observer, pid: u32) {
    if let Some(tx) = events {
        let _ = tx.send(crate::history::Event::Enter(pid));
    }
}
fn leave(events: Observer, pid: u32) {
    if let Some(tx) = events {
        let _ = tx.send(crate::history::Event::Leave(pid));
    }
}

#[cfg(test)]
pub fn launch_profile(profile: &Profile) -> anyhow::Result<u8> {
    launch_observed(profile, None)
}

pub fn launch_observed(profile: &Profile, events: Observer) -> anyhow::Result<u8> {
    let target = profile.resolve_target();
    let working_dir = profile.resolve_working_dir();

    if !target.exists() {
        bail!("target executable does not exist: {}", target.display());
    }

    if !working_dir.exists() {
        bail!(
            "working directory does not exist: {}",
            working_dir.display()
        );
    }

    let mut command = Command::new(&target);
    command.current_dir(&working_dir);
    command.args(&profile.args);
    prepare_command(&mut command);

    let status = match profile.wait_mode {
        WaitMode::None => {
            let child = command
                .spawn()
                .with_context(|| format!("failed to start target {}", target.display()))?;
            enter(events, child.id());
            return Ok(0);
        }
        WaitMode::Root => {
            let mut child = command
                .spawn()
                .with_context(|| format!("failed to start target {}", target.display()))?;
            enter(events, child.id());
            child
                .wait()
                .context("failed while waiting for target process")?
        }
        WaitMode::Job => launch_job(command, events)?,
        WaitMode::ProcessGroup => launch_process_group(command, events)?,
        WaitMode::ProcessName => {
            launch_process_name(command, profile.process_name.as_deref(), events)?
        }
    };

    Ok(normalize_exit_code(status.code()))
}

fn launch_process_name(
    mut command: Command,
    process_name: Option<&str>,
    events: Observer,
) -> anyhow::Result<ExitStatus> {
    let process_name = process_name
        .map(str::trim)
        .filter(|value| !value.is_empty())
        .context("process_name wait mode requires a non-empty process_name")?;
    let mut system = System::new();
    system.refresh_processes(ProcessesToUpdate::All, true);
    let baseline = matching_processes(&system, process_name);

    let mut child = command
        .spawn()
        .context("failed to start process-name launcher")?;
    // A target may finish before its launcher exits (or be the launcher
    // itself). Observe it while the launcher is alive, not only afterwards.
    enter(events, child.id());
    let mut tracking = HashSet::new();
    let mut sample = |system: &System| {
        let current: HashSet<_> = matching_processes(system, process_name)
            .difference(&baseline)
            .copied()
            .collect();
        for p in current.difference(&tracking) {
            enter(events, p.pid.as_u32());
        }
        for p in tracking.difference(&current) {
            leave(events, p.pid.as_u32());
        }
        let any = !current.is_empty();
        tracking = current;
        any
    };
    let mut observed_named_process = false;
    let launcher_status = loop {
        system.refresh_processes(ProcessesToUpdate::All, true);
        observed_named_process |= sample(&system);
        if let Some(status) = child
            .try_wait()
            .context("failed while waiting for process-name launcher")?
        {
            leave(events, child.id());
            break status;
        }
        thread::sleep(PROCESS_NAME_POLL_INTERVAL);
    };

    if !observed_named_process {
        let discovery_started = Instant::now();
        loop {
            system.refresh_processes(ProcessesToUpdate::All, true);
            if sample(&system) {
                break;
            }
            if discovery_started.elapsed() >= PROCESS_NAME_DISCOVERY_TIMEOUT {
                bail!(
                    "process named {process_name:?} did not appear within {} seconds",
                    PROCESS_NAME_DISCOVERY_TIMEOUT.as_secs()
                );
            }
            thread::sleep(PROCESS_NAME_POLL_INTERVAL);
        }
    }

    let wait_started = Instant::now();
    let mut empty_since = None;
    loop {
        system.refresh_processes(ProcessesToUpdate::All, true);
        let has_matching_process = sample(&system);
        if has_matching_process {
            empty_since = None;
        } else {
            let empty_started = empty_since.get_or_insert_with(Instant::now);
            if empty_started.elapsed() >= PROCESS_NAME_EXIT_GRACE {
                break;
            }
        }
        if wait_started.elapsed() >= PROCESS_NAME_MAX_WAIT {
            bail!(
                "process named {process_name:?} was still alive after {} seconds",
                PROCESS_NAME_MAX_WAIT.as_secs()
            );
        }
        thread::sleep(PROCESS_NAME_POLL_INTERVAL);
    }

    Ok(launcher_status)
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
struct ProcessIdentity {
    pid: sysinfo::Pid,
    start_time: u64,
}

fn matching_processes(system: &System, process_name: &str) -> HashSet<ProcessIdentity> {
    system
        .processes_by_exact_name(OsStr::new(process_name))
        .map(|process| ProcessIdentity {
            pid: process.pid(),
            start_time: process.start_time(),
        })
        .collect()
}

fn prepare_command(command: &mut Command) {
    #[cfg(target_os = "windows")]
    windows::prepare_command(command);

    #[cfg(not(target_os = "windows"))]
    let _ = command;
}

#[cfg(target_os = "windows")]
pub(crate) fn launch_job(
    command: Command,
    events: Observer,
) -> anyhow::Result<std::process::ExitStatus> {
    windows::launch_job(command, events)
}

#[cfg(not(target_os = "windows"))]
fn launch_job(_command: Command, _events: Observer) -> anyhow::Result<std::process::ExitStatus> {
    bail!("job wait mode is only supported on Windows")
}

#[cfg(any(target_os = "linux", target_os = "freebsd"))]
pub(crate) fn launch_process_group(
    command: Command,
    events: Observer,
) -> anyhow::Result<std::process::ExitStatus> {
    unix::launch_process_group(command, events)
}

#[cfg(not(any(target_os = "linux", target_os = "freebsd")))]
fn launch_process_group(
    _command: Command,
    _events: Observer,
) -> anyhow::Result<std::process::ExitStatus> {
    bail!("process_group wait mode is only supported on Unix-like systems")
}

fn normalize_exit_code(code: Option<i32>) -> u8 {
    let code = code.unwrap_or(0);
    if code < 0 {
        1
    } else if code > u8::MAX as i32 {
        u8::MAX
    } else {
        code as u8
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::{
        fs,
        path::{Path, PathBuf},
        time::{Duration, Instant, SystemTime, UNIX_EPOCH},
    };
    use steamwrapper_core::Platform;

    struct TempDir(PathBuf);

    impl TempDir {
        fn new(label: &str) -> Self {
            let nonce = SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .expect("system time before Unix epoch")
                .as_nanos();
            let path = std::env::temp_dir().join(format!("steamwrapper-{label}-{nonce}"));
            fs::create_dir_all(&path).expect("create test directory");
            Self(path)
        }

        fn path(&self) -> &Path {
            &self.0
        }
    }

    impl Drop for TempDir {
        fn drop(&mut self) {
            let _ = fs::remove_dir_all(&self.0);
        }
    }

    #[cfg(target_os = "linux")]
    #[test]
    fn process_group_waits_for_descendants_after_launcher_exits() {
        let root = TempDir::new("process-group");
        let marker = root.path().join("descendant-finished.txt");
        let profile = Profile {
            name: "process group fixture".to_string(),
            app_id: Some("process-group-fixture".to_string()),
            platform: Some(Platform::Linux),
            game_dir: root.path().to_path_buf(),
            target: PathBuf::from("/bin/sh"),
            working_dir: Some(PathBuf::from(".")),
            args: vec![
                "-c".to_string(),
                "(sleep 0.4; printf done > \"$1\") & exit 7".to_string(),
                "steamwrapper-process-group-test".to_string(),
                marker.to_string_lossy().to_string(),
            ],
            wait_mode: WaitMode::ProcessGroup,
            process_name: None,
        };

        let started = Instant::now();
        let exit_code = launch_profile(&profile).expect("launch process group fixture");

        assert_eq!(exit_code, 7);
        assert!(
            started.elapsed() >= Duration::from_millis(300),
            "runner returned before the descendant process exited"
        );
        assert_eq!(fs::read_to_string(marker).unwrap(), "done");
    }

    #[cfg(target_os = "linux")]
    #[test]
    fn linux_named_target_fixture() {
        if let Ok(duration) = std::env::var("SW_NAMED_FIXTURE_MS") {
            thread::sleep(Duration::from_millis(duration.parse().unwrap()));
        }
    }

    #[cfg(target_os = "linux")]
    fn named_linux_fixture(root: &TempDir, name: &str) -> PathBuf {
        let path = root.path().join(name);
        fs::copy(std::env::current_exe().unwrap(), &path).expect("copy named fixture binary");
        path
    }

    #[test]
    #[cfg(target_os = "linux")]
    fn process_name_waits_for_a_new_named_process_after_launcher_exits() {
        let root = TempDir::new("process-name");
        let named_process = named_linux_fixture(&root, "sw-game-test");
        let profile = Profile {
            name: "process name fixture".to_string(),
            app_id: Some("process-name-fixture".to_string()),
            platform: Some(Platform::Linux),
            game_dir: root.path().to_path_buf(),
            target: PathBuf::from("/bin/sh"),
            working_dir: Some(PathBuf::from(".")),
            args: vec![
                "-c".to_string(),
                "SW_NAMED_FIXTURE_MS=400 \"$1\" --exact platform::tests::linux_named_target_fixture & exit 7".to_string(),
                "steamwrapper-process-name-test".to_string(),
                named_process.to_string_lossy().to_string(),
            ],
            wait_mode: WaitMode::ProcessName,
            process_name: Some("sw-game-test".to_string()),
        };

        let started = Instant::now();
        let exit_code = launch_profile(&profile).expect("launch process-name fixture");

        assert_eq!(exit_code, 7);
        assert!(
            started.elapsed() >= Duration::from_millis(300),
            "runner returned before the named process exited"
        );
    }

    #[cfg(target_os = "linux")]
    #[test]
    fn process_name_ignores_matching_processes_that_existed_before_launch() {
        let root = TempDir::new("process-name-baseline");
        let named_process = named_linux_fixture(&root, "sw-game-base");
        let mut existing = Command::new(&named_process)
            .env("SW_NAMED_FIXTURE_MS", "2000")
            .args(["--exact", "platform::tests::linux_named_target_fixture"])
            .spawn()
            .expect("start baseline process");
        let profile = Profile {
            name: "process name baseline fixture".to_string(),
            app_id: Some("process-name-baseline-fixture".to_string()),
            platform: Some(Platform::Linux),
            game_dir: root.path().to_path_buf(),
            target: PathBuf::from("/bin/sh"),
            working_dir: Some(PathBuf::from(".")),
            args: vec![
                "-c".to_string(),
                "SW_NAMED_FIXTURE_MS=400 \"$1\" --exact platform::tests::linux_named_target_fixture & exit 7".to_string(),
                "steamwrapper-process-name-baseline-test".to_string(),
                named_process.to_string_lossy().to_string(),
            ],
            wait_mode: WaitMode::ProcessName,
            process_name: Some("sw-game-base".to_string()),
        };

        let started = Instant::now();
        let exit_code = launch_profile(&profile).expect("launch baseline exclusion fixture");

        assert_eq!(exit_code, 7);
        assert!(
            started.elapsed() < Duration::from_millis(1800),
            "runner waited for the pre-existing matching process"
        );
        assert_eq!(existing.try_wait().unwrap(), None);
        existing.kill().expect("stop baseline process");
        existing.wait().expect("reap baseline process");
    }

    #[cfg(target_os = "linux")]
    #[test]
    fn process_name_waits_across_named_process_replacement() {
        let root = TempDir::new("process-name-replacement");
        let named_process = named_linux_fixture(&root, "sw-game-repl");
        let profile = Profile {
            name: "process replacement fixture".to_string(),
            app_id: Some("process-name-replacement-fixture".to_string()),
            platform: Some(Platform::Linux),
            game_dir: root.path().to_path_buf(),
            target: PathBuf::from("/bin/sh"),
            working_dir: Some(PathBuf::from(".")),
            args: vec![
                "-c".to_string(),
                "export SW_NAMED_FIXTURE_MS=500; (\"$1\" --exact platform::tests::linux_named_target_fixture; sleep 0.15; \"$1\" --exact platform::tests::linux_named_target_fixture) & exit 7".to_string(),
                "steamwrapper-process-name-replacement-test".to_string(),
                named_process.to_string_lossy().to_string(),
            ],
            wait_mode: WaitMode::ProcessName,
            process_name: Some("sw-game-repl".to_string()),
        };

        let started = Instant::now();
        let exit_code = launch_profile(&profile).expect("launch process replacement fixture");

        assert_eq!(exit_code, 7);
        assert!(
            started.elapsed() >= Duration::from_millis(900),
            "runner returned before the replacement process exited"
        );
    }

    #[test]
    fn process_name_requires_a_non_empty_name_before_launching() {
        let root = TempDir::new("process-name-missing");
        let marker = root.path().join("target-started.txt");
        let target = if cfg!(target_os = "windows") {
            PathBuf::from("C:\\Windows\\System32\\cmd.exe")
        } else {
            PathBuf::from("/bin/sh")
        };
        let profile = Profile {
            name: "missing process name fixture".to_string(),
            app_id: Some("process-name-missing-fixture".to_string()),
            platform: if cfg!(target_os = "windows") {
                Some(Platform::Windows)
            } else {
                Some(Platform::Linux)
            },
            game_dir: root.path().to_path_buf(),
            target,
            working_dir: Some(PathBuf::from(".")),
            args: if cfg!(target_os = "windows") {
                vec![
                    "/c".to_string(),
                    format!("echo started>\"{}\"", marker.display()),
                ]
            } else {
                vec![
                    "-c".to_string(),
                    "printf started > \"$1\"".to_string(),
                    "steamwrapper-process-name-missing-test".to_string(),
                    marker.to_string_lossy().to_string(),
                ]
            },
            wait_mode: WaitMode::ProcessName,
            process_name: Some("   ".to_string()),
        };

        let error = launch_profile(&profile).expect_err("empty process name must fail");

        assert!(error
            .to_string()
            .contains("requires a non-empty process_name"));
        assert!(
            !marker.exists(),
            "invalid profile still launched the target"
        );
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn process_name_waits_for_a_new_named_process_after_launcher_exits_on_windows() {
        let root = TempDir::new("process-name-windows");
        let test_binary = unique_named_test_binary(&root);
        fs::write(
            root.path().join("process-name-after-launcher.enabled"),
            "enabled",
        )
        .unwrap();
        let script = format!(
            "$env:STEAMWRAPPER_PROCESS_NAME_TEST='1'; Start-Process -WindowStyle Hidden -FilePath '{}' -ArgumentList @('--exact','platform::tests::process_name_windows_descendant_fixture','--nocapture'); exit 7",
            test_binary.to_string_lossy().replace('\'', "''")
        );
        let profile = Profile {
            name: "Windows process name fixture".to_string(),
            app_id: Some("process-name-windows-fixture".to_string()),
            platform: Some(Platform::Windows),
            game_dir: root.path().to_path_buf(),
            target: PathBuf::from("C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe"),
            working_dir: Some(PathBuf::from(".")),
            args: vec!["-NoProfile".to_string(), "-Command".to_string(), script],
            wait_mode: WaitMode::ProcessName,
            process_name: Some(
                test_binary
                    .file_name()
                    .expect("test binary file name")
                    .to_string_lossy()
                    .to_string(),
            ),
        };

        let started = Instant::now();
        let exit_code = launch_profile(&profile).expect("launch Windows process-name fixture");

        assert_eq!(exit_code, 7);
        assert_eq!(
            fs::read_to_string(root.path().join("process-name-child-finished.txt")).unwrap(),
            "done"
        );
        assert!(
            started.elapsed() >= Duration::from_millis(300),
            "runner returned before the named process exited"
        );
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn process_name_windows_descendant_fixture() {
        let before_launcher = Path::new("process-name-before-launcher.enabled").exists();
        if std::env::var_os("STEAMWRAPPER_PROCESS_NAME_TEST").is_none() && !before_launcher {
            return;
        }

        std::thread::sleep(Duration::from_millis(400));
        if before_launcher || Path::new("process-name-after-launcher.enabled").exists() {
            fs::write("process-name-child-finished.txt", "done").expect("record named child exit");
        }
    }

    #[cfg(target_os = "windows")]
    fn unique_named_test_binary(root: &TempDir) -> PathBuf {
        let nonce = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap()
            .as_nanos();
        let named = root.path().join(format!("sw-name-{nonce}.exe"));
        fs::copy(std::env::current_exe().unwrap(), &named)
            .expect("copy uniquely named test fixture");
        named
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn process_name_observes_a_named_process_before_launcher_exits_on_windows() {
        let root = TempDir::new("process-name-before-launcher");
        let named = unique_named_test_binary(&root);
        fs::write(
            root.path().join("process-name-before-launcher.enabled"),
            named.file_name().unwrap().to_string_lossy().as_bytes(),
        )
        .unwrap();
        let profile = Profile {
            name: "named child ends before launcher fixture".to_string(),
            app_id: None,
            platform: Some(Platform::Windows),
            game_dir: root.path().to_path_buf(),
            target: std::env::current_exe().unwrap(),
            working_dir: None,
            args: vec![
                "--exact".to_string(),
                "platform::tests::process_name_windows_slow_launcher_fixture".to_string(),
                "--nocapture".to_string(),
            ],
            wait_mode: WaitMode::ProcessName,
            process_name: Some(named.file_name().unwrap().to_string_lossy().to_string()),
        };
        assert_eq!(
            launch_profile(&profile).expect("observe named child before its launcher exits"),
            7
        );
        assert_eq!(
            fs::read_to_string(root.path().join("process-name-child-finished.txt")).unwrap(),
            "done"
        );
        assert_eq!(
            fs::read_to_string(root.path().join("process-name-launcher-waited.txt")).unwrap(),
            "done"
        );
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn process_name_windows_slow_launcher_fixture() {
        let name = match fs::read_to_string("process-name-before-launcher.enabled") {
            Ok(value) => value,
            Err(_) => return,
        };
        let mut command = Command::new(std::env::current_dir().unwrap().join(name));
        command.args([
            "--exact",
            "platform::tests::process_name_windows_descendant_fixture",
            "--nocapture",
        ]);
        prepare_command(&mut command);
        let status = command.spawn().unwrap().wait().unwrap();
        assert!(status.success(), "named child did not exit normally");
        assert_eq!(
            fs::read_to_string("process-name-child-finished.txt").unwrap(),
            "done"
        );
        fs::write("process-name-launcher-waited.txt", "done").unwrap();
        // Root wait cannot discover this already-finished target afterwards.
        thread::sleep(Duration::from_millis(1200));
        std::process::exit(7);
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn process_name_accepts_the_named_launcher_itself_on_windows() {
        let root = TempDir::new("process-name-direct-launcher");
        let named = unique_named_test_binary(&root);
        fs::write(
            root.path().join("process-name-direct-launcher.enabled"),
            "enabled",
        )
        .unwrap();
        let profile = Profile {
            name: "direct named launcher fixture".to_string(),
            app_id: None,
            platform: Some(Platform::Windows),
            game_dir: root.path().to_path_buf(),
            target: named.clone(),
            working_dir: None,
            args: vec![
                "--exact".to_string(),
                "platform::tests::process_name_windows_direct_launcher_fixture".to_string(),
                "--nocapture".to_string(),
            ],
            wait_mode: WaitMode::ProcessName,
            process_name: Some(named.file_name().unwrap().to_string_lossy().to_string()),
        };
        assert_eq!(
            launch_profile(&profile).expect("observe the named launcher itself"),
            7
        );
        assert_eq!(
            fs::read_to_string(root.path().join("process-name-direct-finished.txt")).unwrap(),
            "done"
        );
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn process_name_windows_direct_launcher_fixture() {
        if !Path::new("process-name-direct-launcher.enabled").exists() {
            return;
        }
        thread::sleep(Duration::from_millis(400));
        fs::write("process-name-direct-finished.txt", "done").unwrap();
        std::process::exit(7);
    }

    #[cfg(not(target_os = "windows"))]
    #[test]
    fn job_mode_fails_before_launching_the_target_on_unsupported_platforms() {
        let root = TempDir::new("job-unsupported");
        let marker = root.path().join("target-started.txt");
        let profile = Profile {
            name: "job fixture".to_string(),
            app_id: Some("job-fixture".to_string()),
            platform: Some(Platform::Linux),
            game_dir: root.path().to_path_buf(),
            target: PathBuf::from("/bin/sh"),
            working_dir: Some(PathBuf::from(".")),
            args: vec![
                "-c".to_string(),
                "printf started > \"$1\"".to_string(),
                "steamwrapper-job-test".to_string(),
                marker.to_string_lossy().to_string(),
            ],
            wait_mode: WaitMode::Job,
            process_name: None,
        };

        let error = launch_profile(&profile).expect_err("job mode must reject unsupported hosts");

        assert!(error
            .to_string()
            .contains("job wait mode is only supported on Windows"));
        assert!(
            !marker.exists(),
            "unsupported mode still launched the target"
        );
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn job_object_waits_for_descendants_after_launcher_exits() {
        let root = TempDir::new("job-object");
        let marker = root.path().join("descendant-finished.txt");
        fs::write(root.path().join("job-object-fixture.enabled"), "enabled")
            .expect("enable Job Object fixture");
        let test_binary = std::env::current_exe().expect("resolve current test binary");
        let profile = Profile {
            name: "job object fixture".to_string(),
            app_id: Some("job-object-fixture".to_string()),
            platform: Some(Platform::Windows),
            game_dir: root.path().to_path_buf(),
            target: test_binary,
            working_dir: Some(PathBuf::from(".")),
            args: vec![
                "--exact".to_string(),
                "platform::tests::job_object_launcher_fixture".to_string(),
                "--nocapture".to_string(),
            ],
            wait_mode: WaitMode::Job,
            process_name: None,
        };

        let started = Instant::now();
        let exit_code = launch_profile(&profile).expect("launch Job Object fixture");

        assert_eq!(exit_code, 7);
        assert!(
            started.elapsed() >= Duration::from_millis(300),
            "runner returned before the descendant process exited"
        );
        assert_eq!(fs::read_to_string(marker).unwrap(), "done");
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn job_object_launcher_fixture() {
        let working_dir = std::env::current_dir().expect("resolve fixture working directory");
        if !working_dir.join("job-object-fixture.enabled").exists() {
            return;
        }

        Command::new(std::env::current_exe().expect("resolve descendant test binary"))
            .args([
                "--exact",
                "platform::tests::job_object_descendant_fixture",
                "--nocapture",
            ])
            .spawn()
            .expect("start Job Object descendant fixture");

        std::process::exit(7);
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn job_object_descendant_fixture() {
        let working_dir = std::env::current_dir().expect("resolve fixture working directory");
        if !working_dir.join("job-object-fixture.enabled").exists() {
            return;
        }

        std::thread::sleep(Duration::from_millis(400));
        fs::write(working_dir.join("descendant-finished.txt"), "done")
            .expect("write Job Object descendant marker");
    }
}

#[cfg(target_os = "windows")]
mod windows;

#[cfg(any(target_os = "linux", target_os = "freebsd"))]
mod unix;
