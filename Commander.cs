// =====================================================================
//  Pally Bediening - alles wat Desktop Commander kan (Jaaps wens, 7 dec 2026)
//  Gemaakt door Jaap Wortel
//
//  Desktop Commander (github.com/wonderwhy-er/DesktopCommanderMCP) is een MCP-server waarmee een AI de computer
//  bedient. Pally Bediening kan hetzelfde, maar dan via Pally (en WhatsApp), en toegankelijk:
//  [D01] Processen: start_process (ook "levende" sessies zoals PowerShell of Python), read_process_output,
//        interact_with_process, force_terminate, list_sessions, list_processes, kill_process
//  [D02] Bestanden: read_file met offset/length (zie Computer.cs), read_multiple_files, edit_block (een stukje
//        vervangen), get_file_info
//  [D03] Zoeken op naam of op tekst in bestanden, op de achtergrond: start_search, get_more_search_results,
//        stop_search, list_searches
//  [D04] Excel (.xlsx) en PDF lezen (PDF: eenvoudige tekst, zonder extra pakketten)
// =====================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using static PallyBediening.Taal;

namespace PallyBediening
{
    static class Commander
    {
        public static void Voeg(List<Actie> l)
        {
            Action<string, string, Risico, Func<Gegevens, string>, Func<Gegevens, string>> nieuw =
                (naam, uitleg, r, beschrijf, doe) => l.Add(new Actie { Naam = naam, Uitleg = uitleg, Risico = r, Beschrijf = beschrijf, Doe = doe });

            // [D01] Processen
            nieuw("start_process", "Start a command-line program or shell as administrator and keep it running as a session (like PowerShell, cmd, python, git, winget). Returns the session pid and the first output. {\"command\": command line, \"timeout_ms\": optional wait for output, default 8000}", Risico.Gevaarlijk,
                g => T("Dit programma starten op de opdrachtregel, als beheerder: ", "Start this on the command line, as administrator: ") + g.S("command"), StartProces);
            nieuw("interact_with_process", "Send a line of input to a running session and get the new output. {\"pid\": number, \"input\": text, \"timeout_ms\": optional}", Risico.Gevaarlijk,
                g => T("Dit typen in de opdrachtregel (sessie ", "Type this in the command line (session ") + g.S("pid") + "): " + g.S("input"), Invoer);
            nieuw("read_process_output", "Read new output of a running session. {\"pid\": number, \"timeout_ms\": optional}", Risico.Lezen,
                g => T("De uitvoer van sessie ", "Read the output of session ") + g.S("pid") + T(" lezen", ""), LeesUitvoer);
            nieuw("force_terminate", "Stop a session that was started with start_process. {\"pid\": number}", Risico.Wijzigen,
                g => T("Sessie ", "Stop session ") + g.S("pid") + T(" stoppen", ""), StopSessie);
            nieuw("list_sessions", "List the sessions started with start_process.", Risico.Lezen,
                g => T("Kijken welke sessies lopen", "See which sessions are running"), g => Sessies());
            nieuw("list_processes", "List running processes (name, pid, memory, window title). {\"filter\": optional part of the name}", Risico.Lezen,
                g => T("Kijken welke processen draaien", "See which processes are running"), g => Processen(g.S("filter")));
            nieuw("kill_process", "Force a process to stop (unsaved work is lost). {\"pid\": number} or {\"name\": process name}", Risico.Gevaarlijk,
                g => T("Dit proces geforceerd stoppen (niet opgeslagen werk gaat verloren): ", "Force this process to stop (unsaved work is lost): ") + (g.Heeft("pid") ? g.S("pid") : g.S("name")), StopProces);

            // [D02] Bestanden
            nieuw("read_multiple_files", "Read several files at once. {\"paths\": [\"file1\", \"file2\"]}", Risico.Lezen,
                g => T("Deze bestanden lezen: ", "Read these files: ") + string.Join(", ", g.L("paths").ToArray()), LeesMeer);
            nieuw("edit_block", "Replace an exact piece of text in a file by new text (small, careful edits). {\"path\": file, \"old_string\": exact text now in the file, \"new_string\": new text, \"expected_replacements\": optional, default 1}", Risico.Wijzigen,
                g => T("In het bestand ", "In the file ") + g.S("path") + T(" dit stukje veranderen: ", " change this piece: ") + Kort(g.S("old_string")) + " -> " + Kort(g.S("new_string")), BewerkBlok);
            nieuw("get_file_info", "Size, dates, attributes and (for text) the number of lines of a file or folder. {\"path\": path}", Risico.Lezen,
                g => T("Gegevens van ", "Information about ") + g.S("path"), BestandInfo);

            // [D03] Zoeken
            nieuw("start_search", "Search in the background for files by name, or for text inside files. Returns a search id and the first results. {\"folder\": where, \"pattern\": text or name to find, \"search_type\": \"files\" or \"content\", \"file_pattern\": optional like *.txt, \"ignore_case\": optional, default true}", Risico.Lezen,
                g => (g.S("search_type") == "content" ? T("Zoeken naar de tekst ", "Search for the text ") : T("Zoeken naar bestanden met ", "Search for files named ")) + "\"" + g.S("pattern") + "\"" + T(" in ", " in ") + g.S("folder"), StartZoeken);
            nieuw("get_more_search_results", "Get more results of a search. {\"search_id\": id, \"offset\": optional number of results to skip}", Risico.Lezen,
                g => T("Meer zoekresultaten ophalen", "Get more search results"), MeerResultaten);
            nieuw("stop_search", "Stop a search. {\"search_id\": id}", Risico.Lezen,
                g => T("Het zoeken stoppen", "Stop the search"), g => { Zoektocht z = Zoek(g.S("search_id")); z.Stop = true; return "Stopped search " + z.Id + "."; });
            nieuw("list_searches", "List the searches.", Risico.Lezen,
                g => T("Kijken welke zoekopdrachten er zijn", "See the searches"), g => Zoektochten());
        }

        static string Kort(string s, int max = 60)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ");
            return s.Length > max ? s.Substring(0, max) + "..." : s;
        }

        // ================= [D01] Processen =================

        class Sessie
        {
            public Process Proces;
            public string Opdracht;
            public DateTime Begin;
            public readonly StringBuilder Nieuw = new StringBuilder();
            public DateTime LaatsteUitvoer = DateTime.Now;
        }

        static readonly Dictionary<int, Sessie> sessies = new Dictionary<int, Sessie>();

        static string StartProces(Gegevens g)
        {
            string opdracht = g.S("command").Trim();
            if (opdracht.Length == 0) throw new OpdrachtFout("No command given.");
            // Alles via cmd /c, zodat ook ingebouwde opdrachten werken; een losse shell (powershell, cmd, python) blijft open.
            string bestand, argumenten;
            string eerste = opdracht.Split(' ')[0].ToLowerInvariant();
            if (eerste == "powershell" || eerste == "powershell.exe" || eerste == "pwsh" || eerste == "pwsh.exe")
            {
                bestand = eerste.StartsWith("pwsh") ? "pwsh.exe" : "powershell.exe";
                string rest = opdracht.Substring(eerste.Length).Trim();
                argumenten = "-NoLogo -NoProfile -ExecutionPolicy Bypass " + (rest.Length > 0 ? rest : "-Command -");
            }
            else if (eerste == "cmd" || eerste == "cmd.exe") { bestand = "cmd.exe"; argumenten = "/Q " + opdracht.Substring(eerste.Length).Trim(); }
            else { bestand = "cmd.exe"; argumenten = "/S /C \"" + opdracht + "\""; }
            var psi = new ProcessStartInfo(bestand, argumenten)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var s = new Sessie { Proces = p, Opdracht = opdracht, Begin = DateTime.Now };
            DataReceivedEventHandler lees = (o, e) => { if (e.Data != null) lock (s.Nieuw) { s.Nieuw.Append(e.Data).Append("\r\n"); s.LaatsteUitvoer = DateTime.Now; } };
            p.OutputDataReceived += lees;
            p.ErrorDataReceived += lees;
            p.Start();
            p.StandardInput.AutoFlush = true;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            lock (sessies) sessies[p.Id] = s;
            string uit = Wacht(s, g.I("timeout_ms", 8000));
            return "Session pid " + p.Id + (p.HasExited ? " (finished, exit code " + p.ExitCode + ")" : " (still running; use read_process_output or interact_with_process)") + ".\r\n" + uit;
        }

        // Wacht tot het proces klaar is, of een tijdje niets meer zegt, of de tijd om is. Geeft de nieuwe uitvoer.
        static string Wacht(Sessie s, int ms)
        {
            ms = Math.Max(200, Math.Min(120000, ms));
            DateTime grens = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < grens)
            {
                if (s.Proces.HasExited) { s.Proces.WaitForExit(); break; }
                bool iets;
                lock (s.Nieuw) iets = s.Nieuw.Length > 0;
                if (iets && (DateTime.Now - s.LaatsteUitvoer).TotalMilliseconds > 1200) break;
                Thread.Sleep(100);
            }
            string uit;
            lock (s.Nieuw) { uit = s.Nieuw.ToString(); s.Nieuw.Clear(); }
            if (uit.Length > 12000) uit = "... (first part cut off)\r\n" + uit.Substring(uit.Length - 12000);
            return uit.Length == 0 ? "(no new output)" : uit;
        }

        static Sessie VindSessie(Gegevens g)
        {
            int pid = g.I("pid", -1);
            Sessie s;
            lock (sessies) if (!sessies.TryGetValue(pid, out s)) throw new OpdrachtFout("There is no session with pid " + pid + ". Use list_sessions.");
            return s;
        }

        static string Invoer(Gegevens g)
        {
            Sessie s = VindSessie(g);
            if (s.Proces.HasExited) throw new OpdrachtFout("Session " + s.Proces.Id + " has finished (exit code " + s.Proces.ExitCode + ").");
            s.Proces.StandardInput.WriteLine(g.S("input"));
            return Wacht(s, g.I("timeout_ms", 8000));
        }

        static string LeesUitvoer(Gegevens g)
        {
            Sessie s = VindSessie(g);
            string uit = Wacht(s, g.I("timeout_ms", 1000));
            return (s.Proces.HasExited ? "Finished (exit code " + s.Proces.ExitCode + ").\r\n" : "Still running.\r\n") + uit;
        }

        static string StopSessie(Gegevens g)
        {
            Sessie s = VindSessie(g);
            try { if (!s.Proces.HasExited) s.Proces.Kill(); } catch { }
            lock (sessies) sessies.Remove(s.Proces.Id);
            return "Session " + g.S("pid") + " stopped.";
        }

        public static void StopAlles()
        {
            lock (sessies)
            {
                foreach (Sessie s in sessies.Values) try { if (!s.Proces.HasExited) s.Proces.Kill(); } catch { }
                sessies.Clear();
            }
        }

        static string Sessies()
        {
            var sb = new StringBuilder();
            lock (sessies)
                foreach (var kv in sessies)
                    sb.Append("- pid ").Append(kv.Key).Append(": ").Append(kv.Value.Opdracht).Append(kv.Value.Proces.HasExited ? " (finished)" : " (running)")
                      .Append(", started ").Append(kv.Value.Begin.ToString("HH:mm:ss")).Append("\r\n");
            return sb.Length == 0 ? "No sessions." : sb.ToString();
        }

        static string Processen(string filter)
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (Process p in Process.GetProcesses().OrderBy(x => x.ProcessName, StringComparer.OrdinalIgnoreCase))
            {
                using (p)
                {
                    if (filter.Length > 0 && p.ProcessName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string titel = "";
                    long geheugen = 0;
                    try { titel = p.MainWindowTitle; geheugen = p.WorkingSet64; } catch { }
                    sb.Append(p.ProcessName).Append(" (pid ").Append(p.Id).Append(", ").Append(geheugen / 1048576).Append(" MB)");
                    if (titel.Length > 0) sb.Append(" window \"").Append(titel).Append('"');
                    sb.Append("\r\n");
                    if (++n >= 400) { sb.Append("... (more; use a filter)\r\n"); break; }
                }
            }
            return n == 0 ? "No processes found." : sb.ToString();
        }

        static readonly string[] NooitStoppen = { "csrss", "wininit", "winlogon", "services", "lsass", "smss", "system", "idle", "svchost", "dwm", "fontdrvhost", "registry", "memory compression" };

        static string StopProces(Gegevens g)
        {
            var lijst = new List<Process>();
            if (g.Heeft("pid")) lijst.Add(Process.GetProcessById(g.I("pid", -1)));
            else
            {
                string naam = g.S("name").Trim();
                if (naam.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) naam = naam.Substring(0, naam.Length - 4);
                lijst.AddRange(Process.GetProcessesByName(naam));
                if (lijst.Count == 0) throw new OpdrachtFout("No process named \"" + naam + "\".");
            }
            var sb = new StringBuilder();
            foreach (Process p in lijst)
                using (p)
                {
                    if (p.Id == Computer.EigenProces) { sb.Append("Pally Bediening itself is not stopped.\r\n"); continue; }
                    if (Array.IndexOf(NooitStoppen, p.ProcessName.ToLowerInvariant()) >= 0) { sb.Append(p.ProcessName).Append(" is part of Windows and is not stopped.\r\n"); continue; }
                    try { p.Kill(); p.WaitForExit(5000); sb.Append("Stopped ").Append(p.ProcessName).Append(" (pid ").Append(p.Id).Append(").\r\n"); }
                    catch (Exception ex) { sb.Append("Could not stop ").Append(p.ProcessName).Append(": ").Append(ex.Message).Append("\r\n"); }
                }
            return sb.ToString();
        }

        // ================= [D02] Bestanden =================

        static string LeesMeer(Gegevens g)
        {
            List<string> paden = g.L("paths");
            if (paden.Count == 0) throw new OpdrachtFout("Give \"paths\" as a list.");
            var sb = new StringBuilder();
            foreach (string p in paden.Take(20))
            {
                sb.Append("===== ").Append(p).Append(" =====\r\n");
                string t;
                try { t = Computer.LeesBestand(p, 0, 0); } catch (Exception ex) { t = "ERROR: " + ex.Message; }
                if (t.Length > 8000) t = t.Substring(0, 8000) + "\r\n... (cut off; read this file alone for more)";
                sb.Append(t).Append("\r\n");
            }
            return sb.ToString();
        }

        static string BewerkBlok(Gegevens g)
        {
            string p = Computer.Pad(g.S("path"));
            if (!File.Exists(p)) throw new OpdrachtFout("File not found: " + p);
            string oud = g.S("old_string"), nieuw = g.S("new_string");
            if (oud.Length == 0) throw new OpdrachtFout("old_string is empty.");
            int verwacht = Math.Max(1, g.I("expected_replacements", 1));
            Encoding codering;
            string tekst;
            using (var r = new StreamReader(p, Encoding.UTF8, true)) { tekst = r.ReadToEnd(); codering = r.CurrentEncoding; }
            // Regeleinden van het bestand aanhouden
            bool crlf = tekst.Contains("\r\n");
            if (crlf) { oud = oud.Replace("\r\n", "\n").Replace("\n", "\r\n"); nieuw = nieuw.Replace("\r\n", "\n").Replace("\n", "\r\n"); }
            int aantal = 0, i = 0;
            while ((i = tekst.IndexOf(oud, i, StringComparison.Ordinal)) >= 0) { aantal++; i += oud.Length; }
            if (aantal == 0)
            {
                // Misschien alleen verschil in hoofdletters of spaties: help Pally met de beste plek.
                int j = tekst.IndexOf(oud.Trim(), StringComparison.OrdinalIgnoreCase);
                throw new OpdrachtFout("old_string was not found in the file." + (j >= 0 ? " A similar piece (other capitals or spaces) is at character " + j + ": \"" + Kort(tekst.Substring(j, Math.Min(200, tekst.Length - j)), 200) + "\"" : " Read the file again and copy the exact text."));
            }
            if (aantal != verwacht) throw new OpdrachtFout("old_string was found " + aantal + " times, expected " + verwacht + ". Give more surrounding text, or set expected_replacements to " + aantal + ".");
            File.Copy(p, p + ".vorige", true);
            File.WriteAllText(p, tekst.Replace(oud, nieuw), codering);
            return "Replaced " + aantal + " time(s) in " + p + ". The old version is kept as " + Path.GetFileName(p) + ".vorige.";
        }

        static string BestandInfo(Gegevens g)
        {
            string p = Computer.Pad(g.S("path"));
            var sb = new StringBuilder();
            if (Directory.Exists(p))
            {
                var d = new DirectoryInfo(p);
                sb.Append("Folder ").Append(d.FullName).Append("\r\nCreated: ").Append(d.CreationTime.ToString("yyyy-MM-dd HH:mm")).Append("\r\nModified: ").Append(d.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                try { sb.Append("\r\nContains: ").Append(d.GetDirectories().Length).Append(" folders, ").Append(d.GetFiles().Length).Append(" files"); } catch { }
                return sb.ToString();
            }
            if (!File.Exists(p)) throw new OpdrachtFout("Not found: " + p);
            var f = new FileInfo(p);
            sb.Append("File ").Append(f.FullName).Append("\r\nSize: ").Append(f.Length).Append(" bytes")
              .Append("\r\nCreated: ").Append(f.CreationTime.ToString("yyyy-MM-dd HH:mm")).Append("\r\nModified: ").Append(f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"))
              .Append("\r\nLast opened: ").Append(f.LastAccessTime.ToString("yyyy-MM-dd HH:mm")).Append("\r\nAttributes: ").Append(f.Attributes)
              .Append("\r\nRead-only: ").Append(f.IsReadOnly ? "yes" : "no");
            if (f.Length < 50 * 1024 * 1024 && Computer.IsTekst(p))
                try { sb.Append("\r\nLines: ").Append(File.ReadLines(p).Count()); } catch { }
            return sb.ToString();
        }

        // ================= [D03] Zoeken op de achtergrond =================

        class Zoektocht
        {
            public string Id, Map, Patroon, Soort;
            public readonly List<string> Resultaten = new List<string>();
            public volatile bool Klaar, Stop;
            public int Doorzocht;
            public DateTime Begin = DateTime.Now;
        }

        static readonly Dictionary<string, Zoektocht> zoektochten = new Dictionary<string, Zoektocht>();
        static int zoekNummer;

        static Zoektocht Zoek(string id)
        {
            Zoektocht z;
            lock (zoektochten) if (!zoektochten.TryGetValue(id ?? "", out z)) throw new OpdrachtFout("There is no search \"" + id + "\". Use list_searches.");
            return z;
        }

        static string StartZoeken(Gegevens g)
        {
            string map = Computer.Pad(g.Heeft("folder") ? g.S("folder") : "~");
            if (!Directory.Exists(map)) throw new OpdrachtFout("Folder not found: " + map);
            string patroon = g.S("pattern");
            if (patroon.Length == 0) throw new OpdrachtFout("No pattern given.");
            bool inhoud = g.S("search_type").ToLowerInvariant() == "content";
            bool hoofdletters = g.Heeft("ignore_case") && !g.B("ignore_case");
            string bestandPatroon = g.S("file_pattern", "*");
            var z = new Zoektocht { Id = "s" + Interlocked.Increment(ref zoekNummer), Map = map, Patroon = patroon, Soort = inhoud ? "content" : "files" };
            lock (zoektochten) zoektochten[z.Id] = z;
            var t = new Thread(() => Zoeken(z, inhoud, hoofdletters, bestandPatroon)) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start();
            t.Join(3000);
            return "Search id " + z.Id + (z.Klaar ? " (finished)" : " (still searching; use get_more_search_results)") + ".\r\n" + Resultaten(z, 0);
        }

        static void Zoeken(Zoektocht z, bool inhoud, bool hoofdletters, string bestandPatroon)
        {
            var vergelijk = hoofdletters ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var stapel = new Stack<string>();
            stapel.Push(z.Map);
            try
            {
                while (stapel.Count > 0 && !z.Stop)
                {
                    string d = stapel.Pop();
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(d))
                        {
                            var di = new DirectoryInfo(sub);
                            if ((di.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue;
                            string n = di.Name;
                            if (n == "node_modules" || n == ".git" || n == "$RECYCLE.BIN") continue;
                            if (!inhoud && n.IndexOf(z.Patroon, vergelijk) >= 0) Voeg(z, sub + "\\");
                            stapel.Push(sub);
                        }
                        foreach (string f in Directory.GetFiles(d, bestandPatroon))
                        {
                            if (z.Stop) break;
                            z.Doorzocht++;
                            if (!inhoud) { if (Path.GetFileName(f).IndexOf(z.Patroon, vergelijk) >= 0) Voeg(z, f); continue; }
                            var fi = new FileInfo(f);
                            if (fi.Length > 20 * 1024 * 1024 || !Computer.IsTekst(f)) continue;
                            int regelNr = 0;
                            foreach (string regel in File.ReadLines(f))
                            {
                                regelNr++;
                                if (regel.IndexOf(z.Patroon, vergelijk) >= 0) Voeg(z, f + ":" + regelNr + ": " + Kort(regel.Trim(), 200));
                                if (z.Stop) break;
                            }
                        }
                    }
                    catch { }
                    if (z.Resultaten.Count >= 5000) break;
                }
            }
            finally { z.Klaar = true; }
        }

        static void Voeg(Zoektocht z, string r) { lock (z.Resultaten) z.Resultaten.Add(r); }

        static string Resultaten(Zoektocht z, int van)
        {
            var sb = new StringBuilder();
            int totaal;
            lock (z.Resultaten)
            {
                totaal = z.Resultaten.Count;
                for (int i = Math.Max(0, van); i < totaal && i < van + 100; i++) sb.Append(z.Resultaten[i]).Append("\r\n");
            }
            sb.Append(totaal).Append(" result(s) so far, ").Append(z.Doorzocht).Append(" files searched").Append(z.Klaar ? ", finished." : ", still searching.");
            if (totaal > van + 100) sb.Append(" More: get_more_search_results with offset ").Append(van + 100).Append('.');
            return sb.ToString();
        }

        static string MeerResultaten(Gegevens g)
        {
            Zoektocht z = Zoek(g.S("search_id"));
            if (!z.Klaar) Thread.Sleep(1500);
            return Resultaten(z, g.I("offset", 0));
        }

        static string Zoektochten()
        {
            var sb = new StringBuilder();
            lock (zoektochten)
                foreach (Zoektocht z in zoektochten.Values)
                    sb.Append("- ").Append(z.Id).Append(": ").Append(z.Soort).Append(" \"").Append(z.Patroon).Append("\" in ").Append(z.Map)
                      .Append(", ").Append(z.Resultaten.Count).Append(" results, ").Append(z.Klaar ? "finished" : "searching").Append("\r\n");
            return sb.Length == 0 ? "No searches." : sb.ToString();
        }

        // ================= [D04] Excel en PDF =================

        // Excel (.xlsx): elk blad als regels met tabs tussen de cellen.
        public static string LeesExcel(string pad)
        {
            var sb = new StringBuilder();
            using (ZipArchive z = ZipFile.OpenRead(pad))
            {
                var gedeeld = new List<string>();
                ZipArchiveEntry ss = z.GetEntry("xl/sharedStrings.xml");
                if (ss != null)
                {
                    var doc = LaadXml(ss);
                    foreach (XmlNode si in doc.GetElementsByTagName("si")) gedeeld.Add(si.InnerText);
                }
                // De namen van de bladen
                var namen = new Dictionary<string, string>();
                ZipArchiveEntry wb = z.GetEntry("xl/workbook.xml");
                ZipArchiveEntry rels = z.GetEntry("xl/_rels/workbook.xml.rels");
                if (wb != null && rels != null)
                {
                    var r = new Dictionary<string, string>();
                    foreach (XmlNode n in LaadXml(rels).GetElementsByTagName("Relationship"))
                        r[n.Attributes["Id"].Value] = "xl/" + n.Attributes["Target"].Value.TrimStart('/').Replace("xl/", "");
                    foreach (XmlNode n in LaadXml(wb).GetElementsByTagName("sheet"))
                    {
                        XmlAttribute id = null;
                        foreach (XmlAttribute a in n.Attributes) if (a.LocalName == "id") id = a;
                        string doel;
                        if (id != null && r.TryGetValue(id.Value, out doel)) namen[doel] = n.Attributes["name"].Value;
                    }
                }
                foreach (ZipArchiveEntry e in z.Entries.Where(x => x.FullName.StartsWith("xl/worksheets/sheet") && x.FullName.EndsWith(".xml")).OrderBy(x => x.FullName.Length).ThenBy(x => x.FullName))
                {
                    string naam;
                    if (!namen.TryGetValue(e.FullName, out naam)) naam = Path.GetFileNameWithoutExtension(e.FullName);
                    sb.Append("=== Sheet \"").Append(naam).Append("\" ===\r\n");
                    XmlDocument doc = LaadXml(e);
                    foreach (XmlNode rij in doc.GetElementsByTagName("row"))
                    {
                        var cellen = new List<string>();
                        foreach (XmlNode c in rij.ChildNodes)
                        {
                            if (c.LocalName != "c") continue;
                            string type = c.Attributes["t"] != null ? c.Attributes["t"].Value : "";
                            string waarde = "";
                            foreach (XmlNode k in c.ChildNodes)
                            {
                                if (k.LocalName == "v") waarde = k.InnerText;
                                else if (k.LocalName == "is") waarde = k.InnerText;
                            }
                            int idx;
                            if (type == "s" && int.TryParse(waarde, out idx) && idx < gedeeld.Count) waarde = gedeeld[idx];
                            string cel = c.Attributes["r"] != null ? c.Attributes["r"].Value : "";
                            cellen.Add(cel + "=" + waarde);
                        }
                        if (cellen.Count > 0) sb.Append(string.Join("\t", cellen.ToArray())).Append("\r\n");
                        if (sb.Length > 60000) { sb.Append("... (cut off)\r\n"); return sb.ToString(); }
                    }
                }
            }
            return sb.ToString();
        }

        static XmlDocument LaadXml(ZipArchiveEntry e)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (Stream s = e.Open()) doc.Load(s);
            return doc;
        }

        // PDF: de tekst uit eenvoudige PDF's (ingepakte stromen uitpakken, tekst tussen haakjes bij Tj/TJ).
        // Werkt niet bij gescande PDF's (alleen plaatjes) en niet altijd bij bijzondere lettertypen.
        public static string LeesPdf(string pad)
        {
            byte[] b = File.ReadAllBytes(pad);
            string ruw = Encoding.GetEncoding(28591).GetString(b);
            var sb = new StringBuilder();
            int van = 0;
            while (true)
            {
                int s = ruw.IndexOf("stream", van, StringComparison.Ordinal);
                if (s < 0) break;
                int begin = s + 6;
                if (begin < ruw.Length && ruw[begin] == '\r') begin++;
                if (begin < ruw.Length && ruw[begin] == '\n') begin++;
                int eind = ruw.IndexOf("endstream", begin, StringComparison.Ordinal);
                if (eind < 0) break;
                string kop = ruw.Substring(Math.Max(0, s - 300), Math.Min(300, s));
                van = eind + 9;
                if (kop.Contains("/Image") || kop.Contains("/XObject") && kop.Contains("/Subtype")) continue;
                byte[] stroom = new byte[eind - begin];
                Array.Copy(b, begin, stroom, 0, stroom.Length);
                string inhoud = null;
                if (kop.Contains("/FlateDecode"))
                {
                    try
                    {
                        using (var ms = new MemoryStream(stroom, 2, Math.Max(0, stroom.Length - 2)))
                        using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                        using (var uit = new MemoryStream())
                        {
                            ds.CopyTo(uit);
                            inhoud = Encoding.GetEncoding(28591).GetString(uit.ToArray());
                        }
                    }
                    catch { inhoud = null; }
                }
                else if (!kop.Contains("/Filter")) inhoud = Encoding.GetEncoding(28591).GetString(stroom);
                if (inhoud == null || (!inhoud.Contains("Tj") && !inhoud.Contains("TJ"))) continue;
                foreach (Match m in Regex.Matches(inhoud, @"\[(.*?)\]\s*TJ|\((.*?)(?<!\\)\)\s*Tj|(T\*|Td|TD|ET)", RegexOptions.Singleline))
                {
                    if (m.Groups[3].Success) { if (m.Groups[3].Value != "Td" || sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append(m.Groups[3].Value == "Td" ? " " : "\n"); continue; }
                    if (m.Groups[1].Success)
                        foreach (Match d in Regex.Matches(m.Groups[1].Value, @"\((.*?)(?<!\\)\)|(-?\d+\.?\d*)"))
                        {
                            if (d.Groups[1].Success) sb.Append(PdfTekst(d.Groups[1].Value));
                            else { double afstand; if (double.TryParse(d.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out afstand) && afstand < -200) sb.Append(' '); }
                        }
                    else sb.Append(PdfTekst(m.Groups[2].Value));
                }
                sb.Append('\n');
                if (sb.Length > 200000) break;
            }
            string tekst = Regex.Replace(sb.ToString(), @"[ \t]+\n", "\n");
            tekst = Regex.Replace(tekst, @"\n{3,}", "\n\n").Trim();
            if (tekst.Length < 20) throw new OpdrachtFout("No readable text found in this PDF (it may be scanned images). Use open_file to open it in a PDF reader.");
            return tekst.Replace("\n", "\r\n");
        }

        static string PdfTekst(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char n = s[++i];
                switch (n)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': break;
                    case 't': sb.Append('\t'); break;
                    case '(': case ')': case '\\': sb.Append(n); break;
                    default:
                        if (n >= '0' && n <= '7')
                        {
                            int j = i, waarde = 0;
                            while (j < s.Length && j < i + 3 && s[j] >= '0' && s[j] <= '7') { waarde = waarde * 8 + (s[j] - '0'); j++; }
                            sb.Append((char)waarde);
                            i = j - 1;
                        }
                        else sb.Append(n);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
