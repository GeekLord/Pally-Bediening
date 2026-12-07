//! [M01] Beheerdersrechten, zoals Dragon: Pally Bediening kan dan ook programma's bedienen die als beheerder draaien.
//! - Eén keer (menu Instellingen, Starten met Windows als beheerder) maakt het programma met één Windows-vraag een taak
//!   in Taakplanner: "Pally Bediening", start bij het inloggen, met de hoogste rechten.
//! - Start je het programma zelf (Startmenu, bureaublad), dan start het via die taak: als beheerder, zonder Windows-vraag.
//! - Het manifest blijft "asInvoker": zonder taak start het gewoon zonder beheerdersrechten.

use crate::basis;
use std::os::windows::process::CommandExt;
use windows::core::{HSTRING, PCWSTR};
use windows::Win32::Foundation::HWND;

pub const TAAK: &str = "Pally Bediening";
const GEEN_VENSTER: u32 = 0x0800_0000;

pub fn is_beheerder() -> bool {
    unsafe { windows::Win32::UI::Shell::IsUserAnAdmin().as_bool() }
}

fn schtasks(args: &[&str]) -> Result<String, String> {
    let uit = std::process::Command::new("schtasks").args(args).creation_flags(GEEN_VENSTER).output().map_err(|e| e.to_string())?;
    let tekst = String::from_utf8_lossy(&uit.stdout).to_string() + &String::from_utf8_lossy(&uit.stderr);
    if uit.status.success() { Ok(tekst) } else { Err(tekst.trim().to_string()) }
}

/// Bestaat de taak?
pub fn taak_bestaat() -> bool {
    schtasks(&["/query", "/tn", TAAK]).is_ok()
}

/// Start het programma via de taak (als beheerder, zonder vraag). true = gelukt.
pub fn start_via_taak() -> bool {
    schtasks(&["/run", "/tn", TAAK]).is_ok()
}

fn xml(s: &str) -> String {
    s.replace('&', "&amp;").replace('<', "&lt;").replace('>', "&gt;").replace('"', "&quot;")
}

/// --maak-taak (als beheerder): de taak maken voor deze gebruiker.
pub fn maak_taak(gebruiker: &str) -> Result<(), String> {
    let exe = std::env::current_exe().map_err(|e| e.to_string())?;
    let inhoud = format!(
        r#"<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Pally Bediening starten met beheerdersrechten.</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{gebruiker}</UserId><Delay>PT10S</Delay></LogonTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>{gebruiker}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context="Author"><Exec><Command>"{exe}"</Command><Arguments>--taak</Arguments></Exec></Actions>
</Task>"#,
        gebruiker = xml(gebruiker),
        exe = xml(&exe.display().to_string())
    );
    // schtasks wil het bestand in UTF-16.
    let mut bytes = vec![0xFF, 0xFE];
    for c in inhoud.encode_utf16() {
        bytes.extend_from_slice(&c.to_le_bytes());
    }
    let pad = std::env::temp_dir().join("pally-bediening-taak.xml");
    std::fs::write(&pad, bytes).map_err(|e| e.to_string())?;
    let r = schtasks(&["/create", "/tn", TAAK, "/xml", &pad.display().to_string(), "/f"]);
    let _ = std::fs::remove_file(&pad);
    r.map(|_| ())
}

/// --verwijder-taak (als beheerder).
pub fn verwijder_taak() -> Result<(), String> {
    schtasks(&["/delete", "/tn", TAAK, "/f"]).map(|_| ())
}

/// Start dezelfde exe als beheerder (Windows vraagt toestemming; die vraag beantwoordt de gebruiker zelf) en wacht.
/// Geeft de afsluitcode (0 = gelukt), of None als het niet startte (bijvoorbeeld: Nee gekozen).
pub fn als_beheerder(args: &str) -> Option<u32> {
    use windows::Win32::System::Threading::{GetExitCodeProcess, WaitForSingleObject, INFINITE};
    use windows::Win32::UI::Shell::{ShellExecuteExW, SEE_MASK_NOCLOSEPROCESS, SHELLEXECUTEINFOW};
    let exe = std::env::current_exe().ok()?;
    let exe = HSTRING::from(exe.as_os_str());
    let werk = HSTRING::from("runas");
    let a = HSTRING::from(args);
    let mut info = SHELLEXECUTEINFOW {
        cbSize: std::mem::size_of::<SHELLEXECUTEINFOW>() as u32,
        fMask: SEE_MASK_NOCLOSEPROCESS,
        hwnd: HWND::default(),
        lpVerb: PCWSTR(werk.as_ptr()),
        lpFile: PCWSTR(exe.as_ptr()),
        lpParameters: PCWSTR(a.as_ptr()),
        nShow: 0,
        ..Default::default()
    };
    unsafe {
        ShellExecuteExW(&mut info).ok()?;
        if info.hProcess.is_invalid() {
            return None;
        }
        WaitForSingleObject(info.hProcess, INFINITE);
        let mut code = 1u32;
        let _ = GetExitCodeProcess(info.hProcess, &mut code);
        let _ = windows::Win32::Foundation::CloseHandle(info.hProcess);
        Some(code)
    }
}

/// De huidige gebruiker als DOMEIN\naam.
pub fn gebruiker() -> String {
    let naam = std::env::var("USERNAME").unwrap_or_default();
    match std::env::var("USERDOMAIN") {
        Ok(d) if !d.is_empty() => format!("{}\\{}", d, naam),
        _ => naam,
    }
}

/// Starten met Windows als beheerder aan of uit (met één Windows-vraag).
pub fn zet_opstarten(aan: bool) -> Result<(), String> {
    let args = if aan { format!("--maak-taak \"{}\"", gebruiker()) } else { "--verwijder-taak".to_string() };
    match als_beheerder(&args) {
        Some(0) => {
            basis::schrijf(if aan { "Taak gemaakt: starten met Windows als beheerder." } else { "Taak weggehaald: niet meer starten met Windows." });
            Ok(())
        }
        Some(_) => Err(basis::t("Het lukte niet. Kijk in het logboek.", "It did not work. Look in the log.")),
        None => Err(basis::t("Windows gaf geen toestemming.", "Windows did not give permission.")),
    }
}
