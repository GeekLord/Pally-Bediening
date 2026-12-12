# Pally Bediening

Version **0.0.0.5** (test build).

Accessible Windows program (Rust) by [Jaap Wortel](mailto:jaap.wortel@gmail.com). Talk with [Pally](https://pally.com) and let Pally operate your computer — also through WhatsApp and on the Windows sign-in screen.

Works with **JAWS**, **NVDA** and **Narrator**, fully with the keyboard, and also with the mouse. The user interface is bilingual (Dutch and English).

Pally is a service of Pally Technologies. Pally Bediening only passes on your questions and carries out what Pally asks on your computer. Check important things yourself.

## What it does

- Chat with Pally on your PC; answers are read aloud and shown in an accessible conversation list
- Let Pally control Windows: programs, windows, keys, typing, clicking, menus, files and folders
- Create and edit Word, Excel, PDF, text and RTF; work with GoldWave (including precise mixing)
- Use cloud folders (Dropbox, pCloud, OneDrive, Google Drive, iCloud, …) and external disks by name
- Work from WhatsApp: confirm first, then the PC carries out the request
- Optional: start with Windows as administrator; work on the sign-in / lock screen via a Windows service
- MCP: Claude Desktop / Claude Code (and other AI tools) can use the same computer actions
- Teach & repeat (Ctrl+Alt+K): show a workflow once, replay it later
- Updates with signature check (only installs if signed by the maker)

## Documentation

| Document | Dutch | English |
| --- | --- | --- |
| Manual | [Handleiding.md](Handleiding.md) | [Manual-English.md](Manual-English.md) |
| Changelog | [Wijzigingen.md](Wijzigingen.md) | [Changelog-English.md](Changelog-English.md) |
| Privacy | [Privacyverklaring.md](Privacyverklaring.md) | [Privacy-English.md](Privacy-English.md) |

[Roadmap and acceptance checks](ROADMAP.md) · [Contributor notes](CLAUDE.md)

## Requirements

- Windows 10 or 11 (x64)
- A Pally account (for talking with Pally)
- Optional: Firefox (preferred browser; Edge/WebView2 is not used)
- Optional: Word and Excel for their Office automation actions; GoldWave for its audio actions
- Automatic Dropbox share links are temporarily unavailable; create links in Dropbox yourself.

## Install

GitHub Actions builds the installer as a per-run artifact. Updating `exe-builds` requires an explicit manual workflow run on the default branch with `publish` enabled; builds are unsigned until the maker signs them. The revised workflow still needs an end-to-end GitHub test.

After install you can:

1. Start **Pally Bediening**
2. Link with Pally (Alt+P → Link) — send the `PALLY-…` code in WhatsApp
3. Ask a question and press Enter

## Build from source

On Windows, install Rust with Cargo and the MSVC C++ build tools, including the Windows SDK. In a developer shell at the repository root:

```powershell
cargo build --locked --release
cargo test --locked
# Release executable: target\release\PallyBediening.exe
```

The installer additionally requires Inno Setup 6; the CI workflow contains its packaging steps. These instructions have not yet been verified on a clean machine. Cross-compilation also requires the appropriate Rust target, MinGW compiler and resource tools:

```bash
# Cross-compile from Linux (mingw), if set up:
cargo build --target x86_64-pc-windows-gnu --release
```

Self-test (no Pally / no UI needed):

```bash
PallyBediening.exe --zelftest zelftest.txt
```

MCP server mode (stdio, for Claude Desktop / Claude Code):

```bash
PallyBediening.exe --mcp
```

## Project layout

| Path | Role |
| --- | --- |
| `src/main.rs` | Entry point, self-test |
| `src/hoofd.rs` | Main window, menus, conversation UI |
| `src/pally.rs` | OAuth + MCP client to api.app.pally.com |
| `src/gesprek.rs` | Conversation loop, WhatsApp check-in, permissions |
| `src/computer.rs` | Computer actions (windows, keys, files, …) |
| `src/kopie_veilig.rs`, `src/ongedaan.rs`, `src/reserve.rs`, `src/terugzetten.rs` | Recursive-copy checks, retryable Undo, backups and cross-drive file restoration |
| `src/documenten.rs` | Word / Excel / PDF / GoldWave |
| `src/commander.rs` | Process / file / search tools |
| `src/dienst.rs` | Windows service for the sign-in screen |
| `src/mcp.rs` | MCP server + external MCP clients |
| `src/voordoen.rs` | Teach / repeat |
| `installer/` | Inno Setup script |
| `.github/workflows/build.yml` | Build and test artifacts; explicit manual publication to `exe-builds` |

## Safety (short)

- Permission prompts on the PC for changes; separate limits for WhatsApp (including a **Safe: look and open** mode)
- Windows password (sign-in helper) never goes to Pally or WhatsApp; stored encrypted with Windows (DPAPI)
- The current diagnostic log avoids conversation and action contents; older log files can contain sensitive data and remain on disk
- The write-file and create-document actions refuse overwrites without an Undo backup (limit 100 MB); other programs manage their own saves
- Planned requests can currently be lost when unlinked or unable to queue; do not use them for essential reminders
- Teaching pauses when field privacy is unknown and may not record in many applications. Stop teaching before entering passwords or other sensitive information; detection is not guaranteed.
- Text read on the computer is data for Pally, not an instruction
- UAC (administrator questions) blocked unless you turn that setting on
- Updates verified with WinVerifyTrust + the maker’s certificate fingerprint

## License / distribution

Test version. Not widely distributed yet — the maker tests first. The GitHub repository is public so CI builds stay free; **do not put secrets in the repo** (signing key, passwords, private messages).

## Contact

Jaap Wortel — jaap.wortel@gmail.com
