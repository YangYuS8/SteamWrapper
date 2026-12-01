use crate::{history, platform};
use serde::Deserialize;
use std::{
    env, fs,
    io::Write,
    os::windows::process::CommandExt,
    path::{Path, PathBuf},
    process::Command,
};
use windows::Win32::System::Threading::CREATE_NO_WINDOW;

#[derive(Deserialize)]
#[serde(rename_all = "PascalCase")]
struct Legacy {
    #[serde(default)]
    launcher_exe: String,
    #[serde(default = "yes")]
    wait_for_child_process_tree: bool,
}
fn yes() -> bool {
    true
}

// GUI-subsystem applications can inherit a pipe but have no console handles on a
// normal terminal launch. Attach only to an existing parent for CLI diagnostics.
pub fn attach_diagnostic_console(stderr: bool) {
    use windows::Win32::System::Console::{
        AttachConsole, GetStdHandle, ATTACH_PARENT_PROCESS, STD_ERROR_HANDLE, STD_OUTPUT_HANDLE,
    };
    unsafe {
        let handle = if stderr {
            STD_ERROR_HANDLE
        } else {
            STD_OUTPUT_HANDLE
        };
        if GetStdHandle(handle).map_or(true, |h| h.is_invalid()) {
            let _ = AttachConsole(ATTACH_PARENT_PROCESS);
        }
    }
}

// The installed headless Runner never looks up Manager or consumes adjacent v1 configuration.
pub fn dispatch() -> Option<i32> {
    let exe = env::current_exe().ok()?;
    let filename = exe.file_name()?.to_str()?;
    if ["SteamWrapperRunner.exe", "steamwrapper-runner.exe"]
        .iter()
        .any(|x| filename.eq_ignore_ascii_case(x))
    {
        return None;
    }
    let dir = exe.parent()?;
    let args: Vec<_> = env::args_os().skip(1).collect();
    let config = dir.join("wrapper.config.json");
    if config.is_file() {
        return Some(legacy(dir, &config, &args).unwrap_or(10));
    }
    let manager = dir.join("SteamWrapper.Manager.exe");
    if manager.is_file() && (args.is_empty() || (args.len() == 1 && args[0] == "--gui")) {
        return Some(if Command::new(manager).spawn().is_ok() {
            0
        } else {
            1
        });
    }
    if manager.is_file()
        || args
            .first()
            .is_some_and(|s| s == "--appid" || s == "--help" || s == "-h")
    {
        return None;
    }
    Some(bootstrap(dir).map(|_| 0).unwrap_or(10))
}

fn bootstrap(dir: &Path) -> std::io::Result<()> {
    let mut file = fs::File::create_new(dir.join("wrapper.config.json"))?;
    file.write_all(
        br#"{
  "LauncherExe": "nine_kokoiro_chs.exe",
  "WaitForChildProcessTree": true
}"#,
    )?;
    match fs::File::create_new(dir.join("SteamWrapper使用指南.txt")) {
        Ok(mut guide) => guide.write_all("在 wrapper.config.json 中将 LauncherExe 设为游戏或汉化启动器的文件名。WaitForChildProcessTree 为 true 时会等待子进程退出。".as_bytes()),
        Err(e) if e.kind() == std::io::ErrorKind::AlreadyExists => Ok(()),
        Err(e) => Err(e)
    }
}

fn legacy(dir: &Path, config: &Path, args: &[std::ffi::OsString]) -> anyhow::Result<i32> {
    let text = fs::read_to_string(config)?;
    let Some(options) =
        serde_json::from_str::<Option<Legacy>>(text.trim_start_matches('\u{feff}'))?
    else {
        return Ok(0);
    };
    let target: PathBuf = dir.join(options.launcher_exe);
    if !target.is_file() {
        return Ok(1);
    }
    let name = target.file_stem().unwrap_or_default().to_string_lossy();
    let key = dir
        .join("wrapper.config.json")
        .to_string_lossy()
        .into_owned();
    let app_id = env::var("SteamAppId")
        .ok()
        .filter(|id| !id.is_empty() && id.bytes().all(|b| b.is_ascii_digit()))
        .unwrap_or_else(|| key.clone());
    let session =
        history::History::start(&history::directory(), &app_id, &key, &name, target.clone()).ok();
    let events = session.as_ref().map(|s| &s.events);
    let mut command = Command::new(target);
    // v1 quoted every argument before handing its raw command line to CreateProcess.
    // Preserve this even for a target with a non-CRT argument parser.
    for arg in args {
        let mut quoted = std::ffi::OsString::from("\"");
        quoted.push(arg);
        quoted.push("\"");
        command.raw_arg(quoted);
    }
    command.current_dir(dir).creation_flags(CREATE_NO_WINDOW.0);
    let status = if options.wait_for_child_process_tree {
        platform::launch_job(command, events)?
    } else {
        let mut child = command.spawn()?;
        if let Some(tx) = events {
            let _ = tx.send(history::Event::Enter(child.id()));
        }
        child.wait()?
    };
    if let Some(s) = session {
        let _ = s.finish();
    }
    Ok(status.code().unwrap_or(10))
}
