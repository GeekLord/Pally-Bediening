//! Pally Bediening: met Pally praten en je computer laten bedienen, ook vanuit WhatsApp en op het inlogscherm.
//! Gemaakt door Jaap Wortel. Werkt met JAWS, NVDA en Verteller.
//!
//! Opdrachtregel:
//!   (niets)                  gewoon starten
//!   --taak                   gestart door Taakplanner (met Windows, als beheerder): op de achtergrond
//!   --herstart               na een andere lettergrootte, kleur of taal: wacht tot het oude venster weg is
//!   --dienst                 (door Windows) de service voor het inlogscherm
//!   --beveiligd              (door de service) het hulpje op het beveiligde bureaublad
//!   --installeer-dienst      (als beheerder) de service installeren
//!   --verwijder-dienst       (als beheerder) de service verwijderen
//!   --maak-taak <gebruiker>  (als beheerder) de taak "starten met Windows als beheerder" maken
//!   --verwijder-taak         (als beheerder) die taak weghalen
//!   --zelftest <uitvoer>     proef voor de bouwronde; schrijft GESLAAGD of MISLUKT
//!   --demo                   venster laten zien zonder Pally (voor schermafbeeldingen)

#![windows_subsystem = "windows"]

mod basis;
mod beheer;
mod bijwerken;
mod commander;
mod computer;
mod dienst;
mod documenten;
mod extra;
mod gesprek;
mod hoofd;
mod mcp;
mod pally;
mod spraak;
mod uia;
mod venster;
mod voordoen;

use std::time::{Duration, Instant};

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let heeft = |a: &str| args.iter().any(|x| x.eq_ignore_ascii_case(a));
    let na = |a: &str| args.iter().position(|x| x.eq_ignore_ascii_case(a)).and_then(|i| args.get(i + 1)).cloned();

    if heeft("--dienst") {
        dienst::draai_dienst();
        return;
    }
    if heeft("--mcp") {
        // Voor Claude Desktop, Claude Code en andere AI-programma's: MCP via stdio.
        com();
        basis::kies_taal();
        mcp::server();
        return;
    }
    if heeft("--beveiligd") {
        com();
        dienst::draai_hulpje();
        return;
    }
    if heeft("--verwijder-alles") {
        // Bij het verwijderen van het programma: service en opstarttaak weg (één Windows-vraag, alleen als ze er zijn).
        if dienst::geinstalleerd() || beheer::taak_bestaat() {
            if beheer::is_beheerder() {
                let _ = dienst::verwijder();
                let _ = beheer::verwijder_taak();
            } else {
                let _ = beheer::als_beheerder("--verwijder-alles");
            }
        }
        std::process::exit(0);
    }
    if heeft("--installeer-dienst") || heeft("--verwijder-dienst") || heeft("--maak-taak") || heeft("--verwijder-taak") {
        let r = if heeft("--installeer-dienst") {
            dienst::installeer()
        } else if heeft("--verwijder-dienst") {
            dienst::verwijder()
        } else if heeft("--maak-taak") {
            beheer::maak_taak(&na("--maak-taak").unwrap_or_else(beheer::gebruiker))
        } else {
            beheer::verwijder_taak()
        };
        if let Err(e) = &r {
            basis::fout(&args.join(" "), e);
        }
        std::process::exit(if r.is_ok() { 0 } else { 1 });
    }
    if heeft("--zelftest") {
        let uit = na("--zelftest").unwrap_or_else(|| "zelftest.txt".into());
        let ok = zelftest(&uit);
        std::process::exit(if ok { 0 } else { 1 });
    }

    com();
    basis::kies_taal();

    if heeft("--herstart") {
        // Wachten tot het oude venster weg is.
        let begin = Instant::now();
        while venster_bestaat() && begin.elapsed() < Duration::from_secs(8) {
            std::thread::sleep(Duration::from_millis(200));
        }
    } else if venster::stuur_opdracht("", "toon") {
        // Draait al: dat venster naar voren halen.
        return;
    }
    // Zelf gestart, en er is een taak om als beheerder te starten: via de taak (zonder Windows-vraag).
    if !heeft("--taak") && !heeft("--demo") && !beheer::is_beheerder() && beheer::taak_bestaat() && beheer::start_via_taak() {
        return;
    }
    basis::schrijf(&format!(
        "{} {} gestart{}{}.",
        basis::NAAM,
        basis::VERSIE,
        if beheer::is_beheerder() { ", als beheerder" } else { "" },
        if heeft("--taak") { ", met Windows" } else { "" }
    ));
    std::panic::set_hook(Box::new(|p| basis::fout("programmafout", p)));
    hoofd::start(heeft("--taak"));
    basis::schrijf("Afgesloten.");
}

fn com() {
    unsafe {
        let _ = windows::Win32::System::Com::CoInitializeEx(None, windows::Win32::System::Com::COINIT_APARTMENTTHREADED);
    }
}

fn venster_bestaat() -> bool {
    unsafe { !windows::Win32::UI::WindowsAndMessaging::FindWindowW(&windows::core::HSTRING::from(venster::KLASSE), None).map(|h| h.0.is_null()).unwrap_or(true) }
}

/// Proef voor de bouwronde: alles wat zonder Pally en zonder scherm te testen is.
fn zelftest(uit: &str) -> bool {
    let map = std::env::temp_dir().join(format!("pally-bediening-zelftest-{}", std::process::id()));
    let _ = std::fs::create_dir_all(&map);
    basis::zet_eigen_map(map.clone());
    let mut verslag = String::new();
    let mut goed = true;
    let mut check = |naam: &str, ok: bool, extra: String| {
        verslag.push_str(&format!("{} {}{}\r\n", if ok { "OK    " } else { "FOUT  " }, naam, if extra.is_empty() { String::new() } else { format!(": {}", extra) }));
        if !ok {
            goed = false;
        }
    };

    // Opdrachten lezen uit een antwoord van Pally
    let r = gesprek::lees("Ik open Word.\n<computer>{\"action\": \"open_program\", \"name\": \"Word\"}</computer>\n<computer>{\"actie\":\"wait\",\"seconds\":2}</computer>");
    check("antwoord lezen", r.opdrachten.len() == 2 && r.opdrachten.iter().all(|o| o.fout.is_none()) && r.tekst == "Ik open Word.", format!("{} opdrachten", r.opdrachten.len()));
    let r = gesprek::lees("<computer>{\"action\": \"bestaat_niet\"}</computer>");
    check("onbekende opdracht", r.opdrachten.len() == 1 && r.opdrachten[0].fout.is_some(), String::new());

    // WhatsApp: alleen bevestigde opdrachten
    basis::zet_aan("afstandbevestigen", true);
    let mut recent = vec![];
    let a = gesprek::afstand_lees("<task confirmed=\"yes\">open Word</task><task confirmed=\"no\">zet muziek aan</task><task>sluit alles</task>", &mut recent);
    check("WhatsApp bevestigen", a.bevestigd == vec!["open Word".to_string()] && a.niet_bevestigd == vec!["sluit alles".to_string()], format!("{:?}", a));
    let a = gesprek::afstand_lees("<task confirmed=\"yes\">open Word</task>", &mut recent);
    check("WhatsApp niet twee keer", a.bevestigd.is_empty(), String::new());

    // Op het inlogscherm maar een paar opdrachten
    gesprek::INLOGSCHERM.store(true, std::sync::atomic::Ordering::SeqCst);
    let r = gesprek::lees("<computer>{\"action\": \"delete\", \"path\": \"C:\\\\x\"}</computer><computer>{\"action\": \"sign_in\"}</computer>");
    check("inlogscherm beperkt", r.opdrachten.len() == 2 && r.opdrachten[0].fout.is_some() && r.opdrachten[1].fout.is_none(), String::new());
    gesprek::INLOGSCHERM.store(false, std::sync::atomic::Ordering::SeqCst);

    // Pally: het briefje weghalen
    let s = pally::zonder_briefje("Hallo Jaap.\n\nRelay note (not for display): iets\n");
    check("relay note weg", s.trim() == "Hallo Jaap.", s);

    // GoldWave-tijden
    check("GoldWave-tijd", documenten::gw_tijd("83.5").map(|t| t == "0:01:23.500").unwrap_or(false), documenten::gw_tijd("83.5").unwrap_or_default());

    // Een Word-, Excel- en PDF-bestand maken en weer lezen
    for soort in ["docx", "xlsx", "pdf", "txt", "rtf"] {
        let pad = map.join(format!("proef.{}", soort));
        let g = computer::Gegevens(serde_json::json!({"path": pad.display().to_string(), "title": "Proef", "text": "Hallo wereld\nTweede regel"}).as_object().unwrap().clone());
        let gemaakt = computer::zoek("create_document").map(|a| (a.doe)(&g));
        let gelezen = commander::lees_bestand(&pad.display().to_string(), 0, 100000);
        let ok = matches!(gemaakt, Some(Ok(_))) && gelezen.as_ref().map(|t| t.contains("Hallo wereld")).unwrap_or(false);
        check(&format!("{} maken en lezen", soort), ok, format!("{:?} / {:?}", gemaakt.map(|r| r.map(|s| basis::kort(&s, 80))), gelezen.map(|s| basis::kort(&s, 80))));
    }

    // De uitleg voor Pally
    let u = gesprek::uitleg(gesprek::Herkomst::OpAfstand);
    check("uitleg voor Pally", u.contains("sign_in") && u.contains("goldwave") && u.contains("create_document"), format!("{} tekens", u.len()));

    // Teksten in het programma
    for (naam, s) in [
        ("Handleiding", include_str!("../Handleiding.txt")),
        ("Manual", include_str!("../Manual-English.txt")),
        ("Privacy", include_str!("../Privacyverklaring.txt")),
        ("Privacy EN", include_str!("../Privacy-English.txt")),
    ] {
        check(naam, s.len() > 500 && s.contains("Pally"), String::new());
    }

    verslag.push_str(if goed { "GESLAAGD\r\n" } else { "MISLUKT\r\n" });
    let _ = std::fs::write(uit, &verslag);
    let _ = std::fs::remove_dir_all(&map);
    goed
}
