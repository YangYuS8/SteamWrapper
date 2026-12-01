#[cfg(windows)]
#[test]
fn completed_job_records_child_and_exit_without_manager() {
    use std::{fs, process::Command, time::SystemTime};
    let dir = std::env::temp_dir().join(format!(
        "sw-游戏 日本-{:?}",
        SystemTime::now()
            .duration_since(SystemTime::UNIX_EPOCH)
            .unwrap()
            .as_nanos()
    ));
    fs::create_dir(&dir).unwrap();
    let config = dir.join("profiles.toml");
    fs::write(
        &config,
        format!(
            r#"version = 2
[profiles."42"]
name = "日本語 游戏"
game_dir = '{}'
target = 'C:\Windows\System32\cmd.exe'
args = ['/d', '/c', 'exit 7']
wait_mode = "job"
"#,
            dir.display()
        ),
    )
    .unwrap();
    let status = Command::new(env!("CARGO_BIN_EXE_steamwrapper-runner"))
        .env_remove("STEAMWRAPPER_HISTORY_DIR")
        .env_remove("STEAMWRAPPER_E2E_ROOT")
        .env("LOCALAPPDATA", &dir)
        .args(["--appid", "42", "--config"])
        .arg(config)
        .args(["--", "original name.exe"])
        .status()
        .unwrap();
    assert_eq!(status.code(), Some(7));
    let files = fs::read_dir(dir.join("SteamWrapper/sessions"))
        .expect("Runner must persist completed session");
    let payload = files
        .filter_map(Result::ok)
        .find(|e| e.path().extension().is_some_and(|s| s == "json"))
        .unwrap();
    let text = fs::read_to_string(payload.path()).unwrap();
    assert!(text.contains("\"finished\":true"));
    assert!(text.contains("cmd.exe"));
    fs::remove_dir_all(dir).unwrap();
}

#[cfg(windows)]
#[test]
fn concurrent_sessions_remain_readable_and_survive_an_interrupted_runner() {
    use std::{
        fs,
        process::Command,
        thread,
        time::{Duration, Instant, SystemTime, UNIX_EPOCH},
    };
    let dir = std::env::temp_dir().join(format!(
        "sw-heartbeat-{}",
        SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap()
            .as_nanos()
    ));
    fs::create_dir(&dir).unwrap();
    let config = dir.join("profiles.toml");
    fs::write(
        &config,
        format!(
            r#"version = 2
[profiles."42"]
name = "heartbeat fixture"
game_dir = '{}'
target = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'
args = ['-NoProfile','-Command','Start-Sleep -Seconds 7']
wait_mode = "root"
"#,
            dir.display()
        ),
    )
    .unwrap();
    let history = dir.join("portable sessions");
    let launch = || {
        Command::new(env!("CARGO_BIN_EXE_steamwrapper-runner"))
            .env_remove("STEAMWRAPPER_HISTORY_DIR")
            .env_remove("STEAMWRAPPER_E2E_ROOT")
            .env("LOCALAPPDATA", &dir)
            .env("STEAMWRAPPER_HISTORY_DIR", &history)
            .args(["--appid", "42", "--config"])
            .arg(&config)
            .spawn()
            .unwrap()
    };
    let mut interrupted = launch();
    let mut completed = launch();
    let read = || -> Vec<serde_json::Value> {
        fs::read_dir(&history)
            .into_iter()
            .flatten()
            .filter_map(Result::ok)
            .filter(|e| e.path().extension().is_some_and(|x| x == "json"))
            .map(|e| serde_json::from_slice(&fs::read(e.path()).unwrap()).unwrap())
            .collect()
    };
    let deadline = Instant::now() + Duration::from_secs(15);
    loop {
        let records = read();
        if records.len() == 2
            && records
                .iter()
                .all(|r| r["last"].as_u64().unwrap() >= r["start"].as_u64().unwrap() + 3500)
        {
            break;
        }
        assert!(
            Instant::now() < deadline,
            "two independent heartbeats expected"
        );
        thread::sleep(Duration::from_millis(30));
    }
    interrupted.kill().unwrap();
    interrupted.wait().unwrap();
    assert!(completed.wait().unwrap().success());
    let records = read();
    assert_eq!(records.len(), 2);
    assert_eq!(records.iter().filter(|r| r["finished"] == false).count(), 1);
    assert!(records
        .iter()
        .all(|r| !r["processes"].as_array().unwrap().is_empty()));
    fs::remove_dir_all(dir).unwrap();
}
