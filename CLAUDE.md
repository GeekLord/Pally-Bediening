# Pally Bediening

Toegankelijk programma (Rust, Windows) van Jaap Wortel: praten met Pally (MCP van pally.com) en Pally de computer laten bedienen.
Voor iedereen (niet alleen Jaap). Werkt met JAWS, NVDA en Verteller, helemaal met het toetsenbord, en ook met de muis.

## Met Jaap praten

- Nederlands, eenvoudige taal, "je" en "jij". Jaap is blind: korte uitleg in stappen, geen visuele verwijzingen. Jaap schrijft geen code.

## Afspraken

- Versie staat in `src/basis.rs` (VERSIE), `app.manifest` en `Cargo.toml`. Nu 0.0.0.3 (Jaap gaf op 11 dec 2026 toestemming). Verder NIET ophogen tot Jaap het zegt.
- Jaap verspreidt het programma nog niet: eerst test hij zelf.
- Bij elke wijziging: `Handleiding.txt`, `Manual-English.txt`, `Wijzigingen.txt`, `Changelog-English.txt` bijwerken (twee talen).
  Nieuwe teksten in de code altijd met `t("nl", "en")`. Geen foutcodes of "error" in meldingen: gewone taal (techniek naar het logboek).
- Logboek: nooit sleutels, wachtwoorden of getypte tekst. Het Windows-wachtwoord gaat nooit naar Pally of WhatsApp.
- Geen Edge/WebView2; browser = Firefox. Defender en Windows-beveiligingsvensters nooit omzeilen.
- Bouwminuten sparen: wijzigingen verzamelen, één push. Geen PR zonder Jaaps vraag.
- Ondertekenen (zie CLAUDE.md van Jaaps andere programma's): sleutel uit Dropbox `/Certificaat Jaap Wortel`, nooit op GitHub.
  Werkwijze: push -> bouwronde zet `PallyBediening.exe` (niet ondertekend) op `exe-builds`; die exe ondertekenen met osslsigncode,
  terugzetten op `exe-builds`, dan Run workflow met `inpakken: true` (bouwt niets, controleert de vingerafdruk, maakt de installer);
  daarna de installer ook ondertekenen en op `exe-builds` zetten.
  Downloadlinks van Dropbox (*.dl.dropboxusercontent.com) zijn in de cloud geblokkeerd. Jaap (7 dec 2026): de sleutel mag
  dan met de Dropbox-tool `fetch` worden gelezen, in de scratchpad gezet, en meteen na het ondertekenen weer weggegooid.

## Bouwen en testen

- Hier: `cargo build --target x86_64-pc-windows-gnu --release` (mingw). Wine 9 crasht hier ("free(): invalid pointer"): niet
  lokaal te starten. Testen gebeurt in de bouwronde (`--zelftest <bestand>`, proefstart, tools/Toegankelijkheid.ps1) en bij Jaap.
- `target/` staat in .gitignore (een rlib is > 100 MB; nooit committen).
- Pakketten: windows 0.58, ureq 3 (rustls, ring), serde_json, chrono, zip, regex, ring, base64, embed-resource 2.
  windows-features: voor WinVerifyTrust + WTHelper* ook Win32_Security_Cryptography_Catalog en _Sip; OCR via
  Media_Ocr + Graphics_Imaging + Storage_Streams (DataWriter -> SoftwareBitmap::CreateCopyWithAlphaFromBuffer).
  DRAWITEMSTRUCT/MEASUREITEMSTRUCT/ODS_SELECTED staan in Win32::UI::Controls.

## Hoe het werkt

- `pally.rs`: MCP (Streamable HTTP), OAuth 2.1 + PKCE, sleutel met DPAPI in pally.dat. Pally antwoordt met
  `<computer>{json}</computer>`-blokken; het programma voert uit (computer.rs, documenten.rs, commander.rs, extra.rs) en meldt terug.
- WhatsApp: elke minuut check_pally. Opdrachten pas na bevestiging (`<task confirmed="yes">`); zonder bevestiging vraagt
  het programma Pally eerst te herhalen en "klopt dat?" te vragen.
- `dienst.rs`: Windows-service PallyBediening (SYSTEM, Program Files + ProgramData met icacls) start `--beveiligd` op
  winsta0\winlogon; named pipe met SDDL, alleen dezelfde exe (SHA-256). Op het inlogscherm maar een paar acties (OP_INLOGSCHERM).
  Zonder Windows-wachtwoord: alleen Enter. Beheerdersvragen (consent.exe) alleen als de instelling `beheerdersvragen` aan staat.
- `beheer.rs`: taak "Pally Bediening" (HighestAvailable) voor starten als beheerder; `--verwijder-alles` bij verwijderen.
- `bijwerken.rs`: UPDATE_ADRES = Jaaps Dropbox-map "/Updates van mijn programma's/Pally Bediening Update" (link gegeven 7 dec 2026; map niet kopiëren of hernoemen). Daarin PallyBediening.exe (ondertekend), versie.txt, Wijzigingen.txt, Changelog-English.txt.
  Update alleen als WinVerifyTrust klopt en de SHA1 van de ondertekenaar die van Jaap is.
- `hoofd.rs`: hoofdvenster, getekende ballonnetjes (LBS_OWNERDRAWVARIABLE + LBS_HASSTRINGS, de schermlezer leest de tekst),
  rechtsklikmenu, status als live region, Alt+F4 = Ja/Nee/Annuleren, Ctrl+Alt+P.

- `mcp.rs`: `--mcp` = MCP-server via stdio voor Claude Desktop/Code (elke Actie is een tool, behalve mcp_*; Ja/Nee bij wijzigen,
  instelling mcptoestemming). Client: mcp.json in eigen_map, acties mcp_list_tools/mcp_call (stdio of url zonder login). Eigen JSON-RPC, geen rmcp.
- Koppelen met Pally (7 dec 2026): de authorize-pagina toont een code PALLY-XXXXXX die de gebruiker in zijn Pally-chat (WhatsApp) stuurt;
  de pagina pollt /mcp/oauth/authorize/status?session=... ({status: pending|completed|expired, redirect_url}). Het programma doet dat zelf
  zonder browser (sessie en code uit de HTML met regex).
- Adres (Jaap, 7 dec 2026): https://api.app.pally.com/mcp (scope "pally", client_id mcc_...), NIET meer agent.pally.com.
  Toolnamen worden met tools/list opgevraagd (Namen in pally.rs; terugval message_pally/text en check_pally/turn_id) en gelogd.
  api.app.pally.com, app.pally.com en agent.pally.com staan in de netwerkinstellingen van de cloud.

- `voordoen.rs` [V01-V06] (Jaap, 7 dec 2026): meekijken met WH_KEYBOARD_LL (alleen aan na Ctrl+Alt+K / "kijk mee" / actie watch_user),
  stappen {window}/{keys,times}/{text}/{password}; foutjes: Ctrl+Alt+Backspace, "foutje" (typen of via Pally), lijst achteraf;
  Backspace en Ctrl+Z ruimen zelf op. Versleuteld in voorgedaan.dat. Nadoen: repeat_shown (met replace), wacht per venster (max 15 s).
  Wachtwoordvakken (ES_PASSWORD of UIA IsPassword) nooit onthouden. Toetsenbordhaak kan virusscanners opvallen: Defender niet omzeilen.

## Stand van zaken

- 7 dec 2026: 0.0.0.1 compileert; eerste bouwronde op GitHub. De repo blijft OPENBAAR (Jaap, 7 dec 2026): een openbare repo bouwt gratis,
  een privé-repo kost bouwminuten. Dus geen geheimen in de repo (sleutel, wachtwoorden, het bericht aan Pally).
  Het bericht aan de makers van Pally (toestemming) staat lokaal, niet in de repo.
