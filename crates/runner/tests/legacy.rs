#![cfg(windows)]
use std::{
    fs,
    process::Command,
    time::{SystemTime, UNIX_EPOCH},
};

#[test]
fn old_game_local_wrapper_forwards_arguments_cwd_environment_and_full_exit_code() {
    let root = std::env::temp_dir().join(format!(
        "sw 旧版 日本語 {}",
        SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap()
            .as_nanos()
    ));
    fs::create_dir(&root).unwrap();
    let wrapper = root.join("SteamWrapper.exe");
    fs::copy(env!("CARGO_BIN_EXE_steamwrapper-runner"), &wrapper).unwrap();
    let run = || {
        let mut c = Command::new(&wrapper);
        c.env_remove("STEAMWRAPPER_HISTORY_DIR")
            .env_remove("STEAMWRAPPER_E2E_ROOT")
            .env("LOCALAPPDATA", &root);
        c
    };
    assert!(run().status().unwrap().success());
    assert!(root.join("SteamWrapper使用指南.txt").is_file());
    fs::write(root.join("wrapper.config.json"), r#"{"LauncherExe":"C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe","WaitForChildProcessTree":false}"#).unwrap();
    fs::write(root.join("起動.ps1"), "[IO.File]::WriteAllText((Join-Path $pwd 'result'), ($env:SW_TEST + '|' + $args[0])); exit 300").unwrap();
    let status = run()
        .env("SW_TEST", "引継")
        .args(["-NoProfile", "-File", "起動.ps1", "中文 two words"])
        .status()
        .unwrap();
    assert_eq!(status.code(), Some(300));
    assert_eq!(
        fs::read_to_string(root.join("result")).unwrap(),
        "引継|中文 two words"
    );
    // The v1 default waits for descendants even when the setting is omitted.
    fs::write(
        root.join("wrapper.config.json"),
        r#"{"LauncherExe":"C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe"}"#,
    )
    .unwrap();
    fs::write(root.join("parent.ps1"), r#"Start-Process -WindowStyle Hidden -FilePath powershell.exe -ArgumentList '-NoProfile -File child.ps1'; exit 278"#).unwrap();
    fs::write(root.join("child.ps1"), "Start-Sleep -Milliseconds 600; [IO.File]::WriteAllText((Join-Path $pwd 'child-ended'), 'ok')").unwrap();
    assert_eq!(
        run()
            .args(["-NoProfile", "-File", "parent.ps1"])
            .status()
            .unwrap()
            .code(),
        Some(278)
    );
    assert_eq!(fs::read_to_string(root.join("child-ended")).unwrap(), "ok");
    fs::write(
        root.join("wrapper.config.json"),
        r#"{"LauncherExe":"missing.exe"}"#,
    )
    .unwrap();
    assert_eq!(run().status().unwrap().code(), Some(1));
    fs::remove_dir_all(root).unwrap();
}
