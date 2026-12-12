# Pally Bediening roadmap

Work in priority order. An unchecked item is still open, even if part of it has shipped. Mark an item complete only when its acceptance checks pass. Record any outstanding Windows, assistive technology or third-party app checks with the item. Release notes belong in [Changelog-English.md](Changelog-English.md) and [Wijzigingen.md](Wijzigingen.md).

## Work in progress

The first implementation pass covers parts of items 1–6 and 9, with regression tests for item 15. None is complete: end-to-end Windows verification, including assistive technology and third-party integrations, remains necessary. The current focus checks reduce misdirected input but cannot guarantee a window will not change between checks. Item 7 is mitigated by temporarily disabling automatic Dropbox links, not yet fixed. Item 8 now pauses recording when field privacy is unknown; Windows verification remains outstanding. The next pass adds recursive-copy safeguards (11), preserves failed Undo entries (part of 10), and separates ordinary build artifacts from explicitly requested publishing (14), with Windows and GitHub verification still outstanding. The latest pass adds bounded, fail-closed backups for write-file/create-document and cross-drive file restoration; cross-drive folders and Windows verification remain open (10). Scheduled-request durability is not yet fixed (12). Locked unit tests have been added to CI (part of 15).

## 1. Before wider distribution

- [ ] **1. Make emergency stop reliable.** `src/hoofd.rs`, `src/gesprek.rs`, `src/mcp.rs`. Cancel first, discard queued work and keep MCP cleanup off the UI thread. Stop during a slow reply or permission prompt, with another request queued, then submit a new request. Only the new request may run.
- [ ] **2. Respect an intentional Exit.** `src/hoofd.rs`, `src/dienst.rs`. With the sign-in helper enabled, confirm Exit stops remote polling until the app is restarted. Test hiding, locking and signing out separately so normal handoff still works.
- [ ] **3. Protect unsaved Office work.** `src/documenten.rs`, `src/gesprek.rs`. Never silently discard Word or Excel edits. Require an explicit choice to discard or leave the document open. A failed or refused save must prevent a later close in the same batch. Test both apps, including new documents.
- [ ] **4. Always confirm deletion.** `src/computer.rs`, `src/gesprek.rs`, `src/mcp.rs`, `src/main.rs`. Match the [manual](Manual-English.md): require a separate confirmation even with permissive defaults, or refuse if nobody can confirm. Check local, WhatsApp, planned and MCP requests in every permission mode.
- [ ] **5. Act only on the intended target.** `src/uia.rs`, `src/computer.rs`, `src/extra.rs`. Reject stale control IDs, failed focus transfers and missing named OCR windows. Test a closed window and a focus change; neither should trigger input elsewhere or whole-screen capture.
- [ ] **6. Keep private content out of diagnostics.** `src/basis.rs`, `src/gesprek.rs`, `src/mcp.rs`, `src/hoofd.rs`. Log metadata rather than questions, replies, action descriptions or content excerpts. Check both logs and support exports for private test strings, including refusal and failure paths. Verify both privacy notices.
- [ ] **7. Verify Dropbox links and preserve the clipboard.** `src/extra.rs`. Accept only a newly supplied share link. Test a pre-existing URL, timeout and an intervening user copy. Never report an old link or overwrite newer clipboard data.

## 2. Reliability and data integrity

- [ ] **8. Pause teaching when field privacy is unknown.** `src/voordoen.rs`, `src/uia.rs`. Notify the user and omit input when password-field detection fails. Check ordinary, protected and unavailable controls.
- [ ] **9. Separate actionable replies from notifications.** `src/pally.rs`, `src/gesprek.rs`. Show `other_messages` without interpreting them as actions. Test mixed, duplicate and incomplete responses and keep check-in messages separate from task confirmations.
- [ ] **10. Make Undo trustworthy.** `src/computer.rs`, `src/documenten.rs`, `src/extra.rs`, `src/ongedaan.rs`, `src/reserve.rs`, `src/terugzetten.rs`, `src/hoofd.rs`. Support cross-drive restoration, keep failed operations available for retry and report failures and backup size limits. Test locked files and files above the backup limit.
- [ ] **11. Reject recursive copy destinations.** `src/computer.rs`, `src/kopie_veilig.rs`. Reject a folder copied to itself or inside itself before creating the destination. Test equivalent paths, nested targets and a valid sibling copy.
- [ ] **12. Keep planned requests until accepted.** `src/extra.rs`, `src/hoofd.rs`. Do not consume or advance a request when unlinked or unable to queue it. Report storage failures. Test restart, retry and recurring requests without duplicate dispatch.
- [ ] **13. Verify GoldWave editing sequences.** `src/documenten.rs`. Check the active sound before closing the original after a paste-new operation. Pass the requested save preference through the final mix. Test both save choices with distinct original and joined sounds.

## 3. Tests, release process and documentation

- [ ] **14. Separate builds from publishing.** `.github/workflows/build.yml`. Use per-commit artifacts for ordinary builds. Only an authorized release run should update `exe-builds`. Verify that PR and branch builds leave published files alone.
- [ ] **15. Run automated Rust checks.** `.github/workflows/build.yml`, `src/main.rs`, `src/pally.rs`, `src/gesprek.rs`. Run locked unit tests on Windows alongside the self-test, add formatting and Clippy checks, and exercise conversations with a fake `Bron`. Provide a non-publishing PR check.
- [ ] **16. Make accessibility a release check.** `tools/Toegankelijkheid.ps1`, `.github/workflows/build.yml`. Require expected controls, names, menus and a complete keyboard focus cycle in both languages. Verify that a missing menu or stuck Tab fails the check.
- [ ] **17. Isolate demo mode.** `src/main.rs`, `src/hoofd.rs`. Use temporary settings and simulated responses. Verify the demo cannot start real workers, check for updates, contact services or change the user's configuration.
- [ ] **18. Document a reproducible setup.** `README.md`, `Manual-English.md`, `Handleiding.md`. Cover Windows build tools, commands, output locations, optional Office and GoldWave dependencies, limitations and external connections. Check the instructions on a clean machine.
