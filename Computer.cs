// =====================================================================
//  Pally Bediening - de computer besturen
//  Gemaakt door Jaap Wortel
//
//  [C01] De opdrachten die Pally mag geven, met hun risico:
//        Lezen      = alleen kijken (vensters, scherm, bestanden lezen, systeem)
//        Wijzigen   = iets doen (programma starten, typen, klikken, bestanden schrijven)
//        Gevaarlijk = PowerShell-opdrachten, afsluiten, herstarten, afmelden
//  [C02] Vensters: lijst, voor zetten, sluiten, kleiner en groter maken
//  [C03] Toetsen en typen (SendInput), klikken en invullen via UI Automation
//  [C04] Het scherm lezen: alle onderdelen van een venster, genummerd (UI Automation, zoals een schermlezer)
//  [C05] Programma's (alle apps uit het Startmenu, ook uit de Store) en websites (altijd Firefox, nooit Edge)
//  [C06] Bestanden en mappen (verwijderen gaat naar de prullenbak)
//  [C07] Geluid, media, klembord, systeem, PowerShell en aan/uit
//  Het programma draait als beheerder (zoals Dragon), dus het kan ook vensters van andere beheerdersprogramma's bedienen.
//  Alleen het scherm van Gebruikersaccountbeheer (de beveiligde UAC-vraag) kan geen enkel programma bedienen.
// =====================================================================

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;
using static PallyBediening.Taal;

namespace PallyBediening
{
    enum Risico { Lezen = 0, Wijzigen = 1, Gevaarlijk = 2 }

    // De gegevens bij een opdracht (uit de JSON van Pally)
    class Gegevens
    {
        readonly Dictionary<string, object> d;
        public Gegevens(Dictionary<string, object> d) { this.d = d ?? new Dictionary<string, object>(); }

        public string S(string naam, string standaard = "")
        {
            object o;
            if (!d.TryGetValue(naam, out o) || o == null) return standaard;
            return Convert.ToString(o, CultureInfo.InvariantCulture);
        }

        public int I(string naam, int standaard)
        {
            int g;
            return int.TryParse(S(naam), NumberStyles.Integer, CultureInfo.InvariantCulture, out g) ? g : standaard;
        }

        public bool B(string naam)
        {
            string s = S(naam).ToLowerInvariant();
            return s == "true" || s == "1" || s == "yes" || s == "ja";
        }

        public bool Heeft(string naam) { return S(naam).Length > 0; }

        // Een lijst (["a", "b"]), of één tekst met komma's of regels ertussen
        public List<string> L(string naam)
        {
            var uit = new List<string>();
            object o;
            if (!d.TryGetValue(naam, out o) || o == null) return uit;
            var lijst = o as System.Collections.IEnumerable;
            if (lijst != null && !(o is string)) { foreach (object x in lijst) if (x != null) uit.Add(Convert.ToString(x, CultureInfo.InvariantCulture)); }
            else foreach (string x in Convert.ToString(o, CultureInfo.InvariantCulture).Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries)) uit.Add(x.Trim());
            return uit;
        }
    }

    class Actie
    {
        public string Naam;                       // voor Pally, bijvoorbeeld "open_program"
        public string Uitleg;                     // voor Pally (Engels), met de gegevens
        public Risico Risico;
        public Func<Gegevens, string> Beschrijf;  // voor jou, in je eigen taal
        public Func<Gegevens, string> Doe;        // geeft het resultaat terug, voor Pally
    }

    // Een fout die Pally moet horen (geen programmafout)
    class OpdrachtFout : Exception { public OpdrachtFout(string t) : base(t) { } }

    static class Computer
    {
        // Het venster waar jij het laatst was, buiten dit programma (bijgehouden door het hoofdvenster).
        public static IntPtr VorigVenster;
        public static int EigenProces = Process.GetCurrentProcess().Id;

        static List<Actie> alle;
        public static List<Actie> Alle { get { if (alle == null) alle = Maak(); return alle; } }

        public static Actie Zoek(string naam)
        {
            foreach (Actie a in Alle) if (string.Equals(a.Naam, naam, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        static string Kort(string s, int max = 80)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ");
            return s.Length > max ? s.Substring(0, max) + "..." : s;
        }

        // [C01] Alle opdrachten
        static List<Actie> Maak()
        {
            var l = new List<Actie>();
            Func<string, string, Risico, Func<Gegevens, string>, Func<Gegevens, string>, Actie> nieuw =
                (naam, uitleg, r, beschrijf, doe) => { var a = new Actie { Naam = naam, Uitleg = uitleg, Risico = r, Beschrijf = beschrijf, Doe = doe }; l.Add(a); return a; };

            // ----- Kijken -----
            nieuw("list_windows", "List all open windows (title and program).", Risico.Lezen,
                g => T("Kijken welke vensters er open zijn", "See which windows are open"), g => Vensters());
            nieuw("read_window", "Read all controls of a window, numbered, with their values (like a screen reader). {\"window\": optional part of the title or program name; default the window the user was last in}. Use the numbers with click and set_field.", Risico.Lezen,
                g => T("Het venster lezen: ", "Read the window: ") + VensterNaam(g), g => LeesVenster(g));
            nieuw("read_focus", "Tell which window and which control have the keyboard focus right now.", Risico.Lezen,
                g => T("Kijken waar de focus staat", "See where the focus is"), g => Focus());
            nieuw("list_programs", "List the installed programs and apps (Start menu). {\"filter\": optional part of the name}", Risico.Lezen,
                g => T("Kijken welke programma's er zijn", "See which programs are installed"), g => Programmas(g.S("filter")));
            nieuw("list_files", "List a folder. {\"folder\": path, \"pattern\": optional, like *.docx}", Risico.Lezen,
                g => T("De map bekijken: ", "Look in the folder: ") + g.S("folder"), g => Bestanden(g.S("folder"), g.S("pattern", "*")));
            nieuw("find_files", "Search files by name, including subfolders. {\"folder\": where to start, \"name\": part of the file name}", Risico.Lezen,
                g => T("Bestanden zoeken met ", "Search files named ") + g.S("name") + T(" in ", " in ") + g.S("folder"), g => ZoekBestanden(g.S("folder"), g.S("name")));
            nieuw("read_file", "Read a text file, Word document (.docx), Excel workbook (.xlsx) or PDF. For long files read part of it: {\"path\": file, \"offset\": optional first line (0 = start, negative = from the end, like -20 for the last 20 lines), \"length\": optional number of lines}", Risico.Lezen,
                g => T("Het bestand lezen: ", "Read the file: ") + g.S("path"), g => LeesBestand(g.S("path"), g.I("offset", 0), g.I("length", 0)));
            nieuw("system_info", "Date, time, Windows version, battery, memory, disks and the active window.", Risico.Lezen,
                g => T("Gegevens van de computer bekijken", "Look at computer information"), g => Systeem());
            nieuw("read_clipboard", "Read the text on the clipboard.", Risico.Lezen,
                g => T("Het klembord lezen", "Read the clipboard"), g => LeesKlembord());
            nieuw("wait", "Wait a number of seconds (max 30), for example after starting a program. {\"seconds\": number}", Risico.Lezen,
                g => T("Even wachten", "Wait a moment"), g => { int s = Math.Max(1, Math.Min(30, g.I("seconds", 2))); Thread.Sleep(s * 1000); return "Waited " + s + " s."; });

            // ----- Doen -----
            nieuw("open_program", "Start a program or app by name (as in the Start menu), or a command like notepad, calc or ms-settings:display. {\"name\": name, \"arguments\": optional}", Risico.Wijzigen,
                g => T("Het programma starten: ", "Start the program: ") + g.S("name") + (g.Heeft("arguments") ? " " + g.S("arguments") : ""), g => StartProgramma(g.S("name"), g.S("arguments")));
            nieuw("open_website", "Open a web address in Firefox. {\"url\": address}", Risico.Wijzigen,
                g => T("Deze website openen in Firefox: ", "Open this website in Firefox: ") + g.S("url"), g => OpenWebsite(g.S("url")));
            nieuw("open_file", "Open a file or folder with its normal program. {\"path\": file or folder}", Risico.Wijzigen,
                g => T("Openen: ", "Open: ") + g.S("path"), g => OpenBestand(g.S("path")));
            nieuw("focus_window", "Bring a window to the front. {\"window\": part of the title or program name}", Risico.Wijzigen,
                g => T("Dit venster voor zetten: ", "Bring this window to the front: ") + g.S("window"), g => { IntPtr h = VindVenster(g.S("window"), true); ZetVoor(h); return "Now in front: " + Win32.Titel(h); });
            nieuw("window", "Close, minimize, maximize or restore a window. {\"window\": part of the title, \"do\": close|minimize|maximize|restore}", Risico.Wijzigen,
                g => VensterDoeTekst(g), g => VensterDoe(g));
            nieuw("press_keys", "Press keys or shortcuts in the window. Several separated by spaces: \"ctrl+s\", \"alt+f4\", \"win+d\", \"tab tab enter\", \"down down space\". {\"keys\": keys, \"window\": optional, \"repeat\": optional}", Risico.Wijzigen,
                g => T("Toetsen indrukken: ", "Press keys: ") + g.S("keys") + (g.I("repeat", 1) > 1 ? " (" + g.I("repeat", 1) + "x)" : "") + VensterErbij(g), g => DrukToetsen(g));
            nieuw("type_text", "Type text at the cursor in the window (new lines become Enter). {\"text\": text, \"window\": optional}", Risico.Wijzigen,
                g => T("Deze tekst typen: ", "Type this text: ") + Kort(g.S("text")) + VensterErbij(g), g => Typ(g));
            nieuw("click", "Activate a control: press a button, open a menu, check a box, select a list item or a link. {\"id\": number from read_window, or \"name\": the name, \"window\": optional}", Risico.Wijzigen,
                g => T("Klikken op: ", "Click: ") + OnderdeelNaam(g) + VensterErbij(g), g => Klik(g));
            nieuw("set_field", "Fill in a text field, replacing its text. {\"id\": number from read_window, or \"name\": the name, \"text\": text, \"window\": optional}", Risico.Wijzigen,
                g => T("Invullen in ", "Fill in ") + OnderdeelNaam(g) + ": " + Kort(g.S("text")) + VensterErbij(g), g => VulIn(g));
            nieuw("write_clipboard", "Put text on the clipboard. {\"text\": text}", Risico.Wijzigen,
                g => T("Op het klembord zetten: ", "Put on the clipboard: ") + Kort(g.S("text")), g => ZetKlembord(g.S("text")));
            nieuw("volume", "Change the sound volume. {\"do\": up|down|mute, \"steps\": optional, each step 2 percent}", Risico.Wijzigen,
                g => T("Het geluid: ", "Sound: ") + g.S("do") + (g.Heeft("steps") ? " " + g.S("steps") : ""), g => Volume(g));
            nieuw("media", "Control the music or video player. {\"do\": play_pause|next|previous|stop}", Risico.Wijzigen,
                g => T("Muziek of video: ", "Music or video: ") + g.S("do"), g => Media(g.S("do")));
            nieuw("write_file", "Write a text file (UTF-8). {\"path\": file, \"text\": text, \"append\": optional true to add at the end}", Risico.Wijzigen,
                g => (g.B("append") ? T("Tekst toevoegen aan ", "Add text to ") : T("Het bestand schrijven: ", "Write the file: ")) + g.S("path"), g => SchrijfBestand(g));
            nieuw("create_folder", "Create a folder. {\"path\": folder}", Risico.Wijzigen,
                g => T("Een map maken: ", "Create a folder: ") + g.S("path"), g => { string p = Pad(g.S("path")); Directory.CreateDirectory(p); return "Created: " + p; });
            nieuw("copy", "Copy a file or folder. {\"from\": path, \"to\": path}", Risico.Wijzigen,
                g => T("Kopiëren: ", "Copy: ") + g.S("from") + T(" naar ", " to ") + g.S("to"), g => Kopieer(g.S("from"), g.S("to"), false));
            nieuw("move", "Move or rename a file or folder. {\"from\": path, \"to\": path}", Risico.Wijzigen,
                g => T("Verplaatsen of hernoemen: ", "Move or rename: ") + g.S("from") + T(" naar ", " to ") + g.S("to"), g => Kopieer(g.S("from"), g.S("to"), true));
            nieuw("delete", "Move a file or folder to the Recycle Bin. {\"path\": path}", Risico.Wijzigen,
                g => T("Naar de prullenbak: ", "To the Recycle Bin: ") + g.S("path"), g => Verwijder(g.S("path")));

            // ----- Gevaarlijk -----
            nieuw("run_command", "Run a PowerShell command as administrator and get its output (max 2 minutes). Only when nothing else works. {\"command\": PowerShell}", Risico.Gevaarlijk,
                g => T("Deze PowerShell-opdracht uitvoeren als beheerder: ", "Run this PowerShell command as administrator: ") + g.S("command"), g => PowerShell(g.S("command")));
            nieuw("power", "Lock, sign out, sleep, restart or shut down the computer. {\"do\": lock|sign_out|sleep|restart|shutdown}", Risico.Gevaarlijk,
                g => AanUitTekst(g.S("do")), g => AanUit(g.S("do")));

            // Alles wat Desktop Commander kan (Commander.cs)
            Commander.Voeg(l);
            return l;
        }

        // ================= [C02] Vensters =================

        public static bool IsEigen(IntPtr h) { return Win32.ProcesVan(h) == EigenProces; }

        static bool IsGewoonVenster(IntPtr h)
        {
            if (!Win32.IsWindowVisible(h)) return false;
            if (Win32.GetWindow(h, Win32.GW_OWNER) != IntPtr.Zero) return false;
            if ((Win32.GetWindowLong(h, Win32.GWL_EXSTYLE) & Win32.WS_EX_TOOLWINDOW) != 0) return false;
            string t = Win32.Titel(h);
            if (t.Length == 0) return false;
            string k = Win32.Klasse(h);
            return k != "Progman" && k != "WorkerW" && k != "Shell_TrayWnd";
        }

        static string ProcesNaam(IntPtr h)
        {
            try { using (Process p = Process.GetProcessById((int)Win32.ProcesVan(h))) return p.ProcessName; }
            catch { return "?"; }
        }

        static List<IntPtr> AlleVensters()
        {
            var uit = new List<IntPtr>();
            Win32.EnumWindows((h, l) => { if (IsGewoonVenster(h) && !IsEigen(h)) uit.Add(h); return true; }, IntPtr.Zero);
            return uit;
        }

        static string Vensters()
        {
            var sb = new StringBuilder();
            IntPtr voor = Doel();
            foreach (IntPtr h in AlleVensters())
                sb.Append("- \"").Append(Win32.Titel(h)).Append("\" (").Append(ProcesNaam(h)).Append(")")
                  .Append(h == voor ? " [user's window]" : "").Append(Win32.IsIconic(h) ? " [minimized]" : "").Append("\r\n");
            return sb.Length == 0 ? "No open windows." : sb.ToString();
        }

        // Het venster waar de opdracht voor is: wat voorop staat, of (als dit programma voorop staat) het vorige venster.
        public static IntPtr Doel()
        {
            IntPtr h = Win32.GetForegroundWindow();
            if (h != IntPtr.Zero && !IsEigen(h)) return h;
            if (VorigVenster != IntPtr.Zero && Win32.IsWindow(VorigVenster)) return VorigVenster;
            return IntPtr.Zero;
        }

        public static IntPtr VindVenster(string naam, bool verplicht)
        {
            if (string.IsNullOrWhiteSpace(naam))
            {
                IntPtr d = Doel();
                if (d == IntPtr.Zero && verplicht) throw new OpdrachtFout("No window is active. Use focus_window or open_program first.");
                return d;
            }
            string z = naam.Trim().ToLowerInvariant();
            IntPtr gevonden = IntPtr.Zero;
            int beste = 0;
            foreach (IntPtr h in AlleVensters())
            {
                string t = Win32.Titel(h).ToLowerInvariant(), p = ProcesNaam(h).ToLowerInvariant();
                int score = t == z ? 4 : p == z ? 3 : t.StartsWith(z) ? 2 : (t.Contains(z) || p.Contains(z)) ? 1 : 0;
                if (score > beste) { beste = score; gevonden = h; }
            }
            if (gevonden == IntPtr.Zero && verplicht) throw new OpdrachtFout("No window found with \"" + naam + "\". Use list_windows to see the open windows.");
            return gevonden;
        }

        public static void ZetVoor(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            if (Win32.IsIconic(h)) Win32.ShowWindow(h, Win32.SW_RESTORE);
            IntPtr nu = Win32.GetForegroundWindow();
            if (nu == h) return;
            uint pid;
            uint draadNu = Win32.GetWindowThreadProcessId(nu, out pid), ik = Win32.GetCurrentThreadId();
            bool vast = draadNu != ik && Win32.AttachThreadInput(ik, draadNu, true);
            Win32.BringWindowToTop(h);
            Win32.SetForegroundWindow(h);
            if (vast) Win32.AttachThreadInput(ik, draadNu, false);
            for (int i = 0; i < 10 && Win32.GetForegroundWindow() != h; i++) Thread.Sleep(50);
            Thread.Sleep(150);
        }

        static string VensterNaam(Gegevens g)
        {
            if (g.Heeft("window")) return g.S("window");
            IntPtr d = Doel();
            return d == IntPtr.Zero ? T("(geen venster)", "(no window)") : Win32.Titel(d);
        }

        static string VensterErbij(Gegevens g)
        {
            return T(" (in ", " (in ") + VensterNaam(g) + ")";
        }

        static string VensterDoeTekst(Gegevens g)
        {
            string w = g.S("window");
            switch (g.S("do").ToLowerInvariant())
            {
                case "close": return T("Dit venster sluiten: ", "Close this window: ") + w;
                case "minimize": return T("Dit venster klein maken: ", "Minimize this window: ") + w;
                case "maximize": return T("Dit venster groot maken: ", "Maximize this window: ") + w;
                default: return T("Dit venster herstellen: ", "Restore this window: ") + w;
            }
        }

        static string VensterDoe(Gegevens g)
        {
            IntPtr h = VindVenster(g.S("window"), true);
            string t = Win32.Titel(h);
            switch (g.S("do").ToLowerInvariant())
            {
                case "close": Win32.PostMessage(h, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(700);
                    return Win32.IsWindow(h) && Win32.IsWindowVisible(h) ? "Asked \"" + t + "\" to close; it is still open (maybe it asks to save: use read_window)." : "Closed: " + t;
                case "minimize": Win32.ShowWindow(h, Win32.SW_MINIMIZE); return "Minimized: " + t;
                case "maximize": Win32.ShowWindow(h, Win32.SW_MAXIMIZE); return "Maximized: " + t;
                case "restore": Win32.ShowWindow(h, Win32.SW_RESTORE); return "Restored: " + t;
                default: throw new OpdrachtFout("\"do\" must be close, minimize, maximize or restore.");
            }
        }

        // ================= [C03] Toetsen, typen, klikken, invullen =================

        static readonly Dictionary<string, ushort> ToetsNamen = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            { "ctrl", 0x11 }, { "control", 0x11 }, { "alt", 0x12 }, { "shift", 0x10 }, { "win", 0x5B }, { "windows", 0x5B },
            { "enter", 0x0D }, { "return", 0x0D }, { "tab", 0x09 }, { "esc", 0x1B }, { "escape", 0x1B }, { "space", 0x20 }, { "spatie", 0x20 },
            { "backspace", 0x08 }, { "delete", 0x2E }, { "del", 0x2E }, { "insert", 0x2D }, { "ins", 0x2D },
            { "home", 0x24 }, { "end", 0x23 }, { "pageup", 0x21 }, { "pagedown", 0x22 }, { "pgup", 0x21 }, { "pgdn", 0x22 },
            { "up", 0x26 }, { "down", 0x28 }, { "left", 0x25 }, { "right", 0x27 },
            { "apps", 0x5D }, { "menu", 0x5D }, { "contextmenu", 0x5D }, { "printscreen", 0x2C }, { "capslock", 0x14 }, { "numlock", 0x90 },
            { "volumeup", 0xAF }, { "volumedown", 0xAE }, { "volumemute", 0xAD }, { "playpause", 0xB3 }, { "nexttrack", 0xB0 }, { "prevtrack", 0xB1 },
            { "plus", 0xBB }, { "minus", 0xBD }, { "comma", 0xBC }, { "period", 0xBE }
        };

        static readonly HashSet<ushort> Uitgebreid = new HashSet<ushort> { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5D, 0x90 };

        // "ctrl+shift+s" -> lijst virtuele toetsen. Geeft null als een naam onbekend is.
        public static List<ushort> LeesToetscombinatie(string combinatie)
        {
            var uit = new List<ushort>();
            foreach (string deel0 in combinatie.Split('+'))
            {
                string deel = deel0.Trim();
                if (deel.Length == 0) continue;
                ushort vk;
                if (ToetsNamen.TryGetValue(deel, out vk)) uit.Add(vk);
                else if (deel.Length == 1 && char.IsLetterOrDigit(deel[0]) && deel[0] < 128) uit.Add((ushort)char.ToUpperInvariant(deel[0]));
                else if (Regex.IsMatch(deel, @"^[fF]([1-9]|1\d|2[0-4])$")) uit.Add((ushort)(0x70 + int.Parse(deel.Substring(1)) - 1));
                else return null;
            }
            return uit.Count == 0 ? null : uit;
        }

        public static List<List<ushort>> LeesToetsen(string toetsen)
        {
            var uit = new List<List<ushort>>();
            foreach (string c in Regex.Split(toetsen.Trim(), @"[\s,;]+"))
            {
                if (c.Length == 0) continue;
                var combi = LeesToetscombinatie(c);
                if (combi == null) throw new OpdrachtFout("Unknown key: \"" + c + "\". Use names like ctrl, alt, shift, win, enter, tab, esc, space, up, down, f1, a, 1.");
                uit.Add(combi);
            }
            if (uit.Count == 0) throw new OpdrachtFout("No keys given.");
            return uit;
        }

        static void DrukCombinatie(List<ushort> combi)
        {
            var invoer = new List<Win32.INPUT>();
            foreach (ushort vk in combi) invoer.Add(Win32.Toets(vk, false, Uitgebreid.Contains(vk)));
            for (int i = combi.Count - 1; i >= 0; i--) invoer.Add(Win32.Toets(combi[i], true, Uitgebreid.Contains(combi[i])));
            Win32.Stuur(invoer.ToArray());
            Thread.Sleep(60);
        }

        static void NaarDoel(Gegevens g)
        {
            IntPtr h = VindVenster(g.S("window"), false);
            if (h == IntPtr.Zero) throw new OpdrachtFout("No window is active. Use focus_window or open_program first.");
            ZetVoor(h);
        }

        static string DrukToetsen(Gegevens g)
        {
            var reeks = LeesToetsen(g.S("keys"));
            NaarDoel(g);
            int keer = Math.Max(1, Math.Min(50, g.I("repeat", 1)));
            for (int k = 0; k < keer; k++) foreach (var c in reeks) DrukCombinatie(c);
            Thread.Sleep(300);
            return "Pressed " + g.S("keys") + (keer > 1 ? " " + keer + " times" : "") + ". Window now: " + Win32.Titel(Win32.GetForegroundWindow());
        }

        static string Typ(Gegevens g)
        {
            string tekst = g.S("text");
            if (tekst.Length == 0) throw new OpdrachtFout("No text given.");
            NaarDoel(g);
            TypTekst(tekst);
            return "Typed " + tekst.Length + " characters in " + Win32.Titel(Win32.GetForegroundWindow()) + ".";
        }

        public static void TypTekst(string tekst)
        {
            tekst = tekst.Replace("\r\n", "\n").Replace("\r", "\n");
            var invoer = new List<Win32.INPUT>();
            foreach (char c in tekst)
            {
                if (c == '\n') { invoer.Add(Win32.Toets(0x0D, false, false)); invoer.Add(Win32.Toets(0x0D, true, false)); }
                else if (c == '\t') { invoer.Add(Win32.Toets(0x09, false, false)); invoer.Add(Win32.Toets(0x09, true, false)); }
                else { invoer.Add(Win32.Teken(c, false)); invoer.Add(Win32.Teken(c, true)); }
                if (invoer.Count >= 200) { Win32.Stuur(invoer.ToArray()); invoer.Clear(); Thread.Sleep(20); }
            }
            Win32.Stuur(invoer.ToArray());
            Thread.Sleep(100);
        }

        // ----- UI Automation -----
        // De onderdelen van de laatste read_window, zodat Pally ze met een nummer kan aanwijzen.
        static List<AutomationElement> genummerd = new List<AutomationElement>();
        static IntPtr genummerdVenster;

        static string OnderdeelNaam(Gegevens g)
        {
            if (g.Heeft("id"))
            {
                int n = g.I("id", 0);
                if (n >= 1 && n <= genummerd.Count)
                    try { return "\"" + genummerd[n - 1].Current.Name + "\" (" + T("nummer ", "number ") + n + ")"; } catch { }
                return T("nummer ", "number ") + n;
            }
            return "\"" + g.S("name") + "\"";
        }

        static string Soort(AutomationElement e)
        {
            try { return e.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""); } catch { return "?"; }
        }

        // Voer iets uit met een tijdslimiet: sommige programma's reageren niet en dan blijft UI Automation hangen.
        static T MetLimiet<T>(Func<T> f, int seconden, string wat)
        {
            T uit = default(T);
            Exception fout = null;
            var t = new Thread(() => { try { uit = f(); } catch (Exception ex) { fout = ex; } });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            if (!t.Join(seconden * 1000)) throw new OpdrachtFout(wat + " took longer than " + seconden + " seconds; the program may not be responding.");
            if (fout != null) throw fout is OpdrachtFout ? fout : new OpdrachtFout(wat + " failed: " + fout.Message);
            return uit;
        }

        static string LeesVenster(Gegevens g)
        {
            IntPtr h = VindVenster(g.S("window"), true);
            return MetLimiet(() => LeesVensterNu(h), 25, "Reading the window");
        }

        static string LeesVensterNu(IntPtr h)
        {
            AutomationElement wortel = AutomationElement.FromHandle(h);
            var sb = new StringBuilder();
            var lijst = new List<AutomationElement>();
            sb.Append("Window \"").Append(Win32.Titel(h)).Append("\" (").Append(ProcesNaam(h)).Append(")\r\n");
            Loop(TreeWalker.ControlViewWalker, wortel, 0, sb, lijst);
            genummerd = lijst;
            genummerdVenster = h;
            if (sb.Length > 14000) { sb.Length = 14000; sb.Append("\r\n... (cut off; ask for a smaller part or use find_files/read_file)"); }
            return sb.ToString();
        }

        static void Loop(TreeWalker w, AutomationElement e, int diepte, StringBuilder sb, List<AutomationElement> lijst)
        {
            if (diepte > 14 || lijst.Count >= 600) return;
            AutomationElement kind;
            try { kind = w.GetFirstChild(e); } catch { return; }
            while (kind != null && lijst.Count < 600)
            {
                try
                {
                    var c = kind.Current;
                    if (!c.IsOffscreen || c.ControlType == ControlType.MenuItem || c.ControlType == ControlType.TabItem)
                    {
                        lijst.Add(kind);
                        sb.Append(new string(' ', diepte * 2)).Append('[').Append(lijst.Count).Append("] ").Append(Soort(kind));
                        if (c.Name.Length > 0) sb.Append(" \"").Append(Kort(c.Name, 150)).Append('"');
                        string waarde = Waarde(kind);
                        if (waarde != null) sb.Append(" = \"").Append(Kort(waarde, 400)).Append('"');
                        if (!c.IsEnabled) sb.Append(" (disabled)");
                        if (c.HasKeyboardFocus) sb.Append(" (FOCUS)");
                        string staat = Staat(kind);
                        if (staat.Length > 0) sb.Append(' ').Append(staat);
                        sb.Append("\r\n");
                    }
                    Loop(w, kind, diepte + 1, sb, lijst);
                }
                catch { }
                try { kind = w.GetNextSibling(kind); } catch { break; }
            }
        }

        static string Waarde(AutomationElement e)
        {
            object p;
            try
            {
                if (e.TryGetCurrentPattern(ValuePattern.Pattern, out p)) { string v = ((ValuePattern)p).Current.Value; return string.IsNullOrEmpty(v) ? null : v; }
                if (e.TryGetCurrentPattern(TextPattern.Pattern, out p)) { string v = ((TextPattern)p).DocumentRange.GetText(3000); return string.IsNullOrEmpty(v) ? null : v; }
                if (e.TryGetCurrentPattern(RangeValuePattern.Pattern, out p)) return ((RangeValuePattern)p).Current.Value.ToString(CultureInfo.InvariantCulture);
            }
            catch { }
            return null;
        }

        static string Staat(AutomationElement e)
        {
            var delen = new List<string>();
            object p;
            try
            {
                if (e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) delen.Add(((TogglePattern)p).Current.ToggleState == ToggleState.On ? "(checked)" : "(not checked)");
                if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p) && ((SelectionItemPattern)p).Current.IsSelected) delen.Add("(selected)");
                if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p))
                {
                    var s = ((ExpandCollapsePattern)p).Current.ExpandCollapseState;
                    if (s == ExpandCollapseState.Expanded) delen.Add("(open)");
                    else if (s == ExpandCollapseState.Collapsed) delen.Add("(closed)");
                }
            }
            catch { }
            return string.Join(" ", delen.ToArray());
        }

        static AutomationElement VindOnderdeel(Gegevens g, IntPtr venster)
        {
            if (g.Heeft("id"))
            {
                int n = g.I("id", 0);
                if (n < 1 || n > genummerd.Count) throw new OpdrachtFout("There is no control number " + n + ". Use read_window first.");
                if (!g.Heeft("window") && genummerdVenster != IntPtr.Zero && !Win32.IsWindow(genummerdVenster)) throw new OpdrachtFout("That window is gone. Use read_window again.");
                return genummerd[n - 1];
            }
            string naam = g.S("name").Trim();
            if (naam.Length == 0) throw new OpdrachtFout("Give \"id\" (from read_window) or \"name\".");
            AutomationElement wortel = AutomationElement.FromHandle(venster);
            AutomationElementCollection alle = wortel.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            AutomationElement beste = null;
            int besteScore = 0;
            string z = naam.ToLowerInvariant();
            foreach (AutomationElement e in alle)
            {
                string n;
                try { n = (e.Current.Name ?? "").ToLowerInvariant(); if (!e.Current.IsEnabled) continue; } catch { continue; }
                n = n.Replace("&", "");
                int score = n == z ? 3 : n.StartsWith(z) ? 2 : n.Contains(z) ? 1 : 0;
                if (score > besteScore) { besteScore = score; beste = e; if (score == 3) break; }
            }
            if (beste == null) throw new OpdrachtFout("No control named \"" + naam + "\" found. Use read_window to see the controls.");
            return beste;
        }

        static string Klik(Gegevens g)
        {
            IntPtr h = VindVenster(g.S("window"), true);
            return MetLimiet(() =>
            {
                AutomationElement e = VindOnderdeel(g, h);
                string naam = e.Current.Name;
                object p;
                string hoe;
                if (e.TryGetCurrentPattern(InvokePattern.Pattern, out p)) { ((InvokePattern)p).Invoke(); hoe = "pressed"; }
                else if (e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) { ((TogglePattern)p).Toggle(); hoe = "toggled, now " + ((TogglePattern)p).Current.ToggleState; }
                else if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) { ((SelectionItemPattern)p).Select(); hoe = "selected"; }
                else if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p))
                {
                    var ec = (ExpandCollapsePattern)p;
                    if (ec.Current.ExpandCollapseState == ExpandCollapseState.Expanded) { ec.Collapse(); hoe = "closed"; } else { ec.Expand(); hoe = "opened"; }
                }
                else
                {
                    // Geen patroon: dan echt klikken met de muis, midden op het onderdeel.
                    ZetVoor(h);
                    System.Windows.Point punt;
                    if (!e.TryGetClickablePoint(out punt))
                    {
                        var r = e.Current.BoundingRectangle;
                        if (r.IsEmpty) throw new OpdrachtFout("\"" + naam + "\" cannot be clicked (not visible).");
                        punt = new System.Windows.Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                    }
                    Win32.Klik((int)punt.X, (int)punt.Y);
                    hoe = "clicked with the mouse";
                }
                Thread.Sleep(500);
                return "\"" + naam + "\" " + hoe + ". Window now in front: " + Win32.Titel(Win32.GetForegroundWindow());
            }, 20, "Clicking");
        }

        static string VulIn(Gegevens g)
        {
            IntPtr h = VindVenster(g.S("window"), true);
            string tekst = g.S("text");
            return MetLimiet(() =>
            {
                AutomationElement e = VindOnderdeel(g, h);
                string naam = e.Current.Name;
                object p;
                if (e.TryGetCurrentPattern(ValuePattern.Pattern, out p) && !((ValuePattern)p).Current.IsReadOnly)
                {
                    try { ((ValuePattern)p).SetValue(tekst); return "Filled in \"" + naam + "\"."; } catch { }
                }
                // Anders: focus erop, alles selecteren en typen.
                ZetVoor(h);
                try { e.SetFocus(); } catch { }
                Thread.Sleep(150);
                DrukCombinatie(new List<ushort> { 0x11, (ushort)'A' });
                TypTekst(tekst);
                return "Typed into \"" + naam + "\".";
            }, 20, "Filling in");
        }

        static string Focus()
        {
            IntPtr h = Doel();
            string uit = "Active window: " + (h == IntPtr.Zero ? "(none)" : "\"" + Win32.Titel(h) + "\" (" + ProcesNaam(h) + ")");
            try
            {
                uit += MetLimiet(() =>
                {
                    AutomationElement f = AutomationElement.FocusedElement;
                    if (f == null || f.Current.ProcessId == EigenProces) return "";
                    string w = Waarde(f);
                    return "\r\nFocus: " + Soort(f) + " \"" + f.Current.Name + "\"" + (w != null ? " = \"" + Kort(w, 400) + "\"" : "");
                }, 10, "Reading the focus");
            }
            catch { }
            return uit;
        }

        // ================= [C05] Programma's en websites =================

        class App { public string Naam, Pad; }

        // Alle apps van het Startmenu (ook Store-apps), via de map shell:AppsFolder. Moet op een STA-draad.
        static List<App> Apps()
        {
            return InSta(() =>
            {
                var uit = new List<App>();
                Type t = Type.GetTypeFromProgID("Shell.Application");
                object shell = Activator.CreateInstance(t);
                object map = Roep(shell, "NameSpace", "shell:AppsFolder");
                if (map == null) return uit;
                object items = Roep(map, "Items");
                int n = (int)items.GetType().InvokeMember("Count", BindingFlags.GetProperty, null, items, null);
                for (int i = 0; i < n; i++)
                {
                    object it = Roep(items, "Item", i);
                    string naam = (string)it.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, it, null);
                    string pad = (string)it.GetType().InvokeMember("Path", BindingFlags.GetProperty, null, it, null);
                    if (!string.IsNullOrEmpty(naam) && !string.IsNullOrEmpty(pad)) uit.Add(new App { Naam = naam, Pad = pad });
                }
                return uit;
            });
        }

        static object Roep(object o, string methode, params object[] args)
        {
            return o.GetType().InvokeMember(methode, BindingFlags.InvokeMethod, null, o, args);
        }

        public static T InSta<T>(Func<T> f)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return f();
            T uit = default(T);
            Exception fout = null;
            var t = new Thread(() => { try { uit = f(); } catch (Exception ex) { fout = ex; } });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            if (!t.Join(30000)) throw new OpdrachtFout("Windows did not answer within 30 seconds.");
            if (fout != null) throw fout;
            return uit;
        }

        static string Programmas(string filter)
        {
            var apps = Apps();
            var sb = new StringBuilder();
            int n = 0;
            foreach (App a in apps.OrderBy(x => x.Naam, StringComparer.CurrentCultureIgnoreCase))
            {
                if (filter.Length > 0 && a.Naam.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                sb.Append("- ").Append(a.Naam).Append("\r\n");
                if (++n >= 400) { sb.Append("... (more; use a filter)\r\n"); break; }
            }
            return n == 0 ? "No programs found" + (filter.Length > 0 ? " with \"" + filter + "\"" : "") + "." : sb.ToString();
        }

        static string StartProgramma(string naam, string argumenten)
        {
            naam = naam.Trim();
            if (naam.Length == 0) throw new OpdrachtFout("No program name given.");
            // Eerst de apps van het Startmenu, op naam.
            if (argumenten.Length == 0 && !naam.Contains("\\") && !naam.Contains(":"))
            {
                App beste = null;
                int besteScore = 0;
                string z = naam.ToLowerInvariant();
                foreach (App a in Apps())
                {
                    string n = a.Naam.ToLowerInvariant();
                    int score = n == z ? 3 : n.StartsWith(z) ? 2 : n.Contains(z) ? 1 : 0;
                    if (score > besteScore || (score == besteScore && beste != null && score > 0 && a.Naam.Length < beste.Naam.Length)) { besteScore = score; beste = a; }
                }
                if (beste != null && besteScore >= 2 || (beste != null && besteScore == 1 && !LijktOpOpdracht(naam)))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + beste.Pad) { UseShellExecute = true });
                    return "Started " + beste.Naam + ". It may take a few seconds; use wait and then list_windows or read_window.";
                }
            }
            // Anders: een opdracht of pad (notepad, calc, ms-settings:display, C:\...\x.exe)
            try
            {
                Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(naam), argumenten) { UseShellExecute = true });
                return "Started " + naam + (argumenten.Length > 0 ? " " + argumenten : "") + ".";
            }
            catch (Exception ex) { throw new OpdrachtFout("Could not start \"" + naam + "\": " + ex.Message + ". Use list_programs to see the exact names."); }
        }

        static bool LijktOpOpdracht(string naam) { return Regex.IsMatch(naam, @"^[a-z0-9_\-]+(\.exe)?$") && naam == naam.ToLowerInvariant(); }

        // Firefox zoeken (Jaap wil geen Edge).
        public static string Firefox()
        {
            foreach (RegistryKey basis in new[] { Registry.CurrentUser, Registry.LocalMachine })
                try
                {
                    using (RegistryKey k = basis.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\firefox.exe"))
                    {
                        string p = k == null ? null : k.GetValue("") as string;
                        if (!string.IsNullOrEmpty(p) && File.Exists(p.Trim('"'))) return p.Trim('"');
                    }
                }
                catch { }
            foreach (string m in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("LOCALAPPDATA") })
            {
                if (string.IsNullOrEmpty(m)) continue;
                string p = Path.Combine(m, "Mozilla Firefox", "firefox.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        public static string OpenWebsite(string url)
        {
            url = url.Trim();
            if (url.Length == 0) throw new OpdrachtFout("No address given.");
            if (!Regex.IsMatch(url, @"^[a-z][a-z0-9+.\-]*:", RegexOptions.IgnoreCase)) url = "https://" + url;
            if (!Regex.IsMatch(url, @"^(https?|ftp|mailto):", RegexOptions.IgnoreCase)) throw new OpdrachtFout("Only http and https addresses.");
            string ff = Firefox();
            if (ff != null) { Process.Start(new ProcessStartInfo(ff, "\"" + url + "\"") { UseShellExecute = false }); return "Opened in Firefox: " + url; }
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return "Firefox was not found; opened in the default browser: " + url;
        }

        static string OpenBestand(string pad)
        {
            string p = Pad(pad);
            if (!File.Exists(p) && !Directory.Exists(p)) throw new OpdrachtFout("Not found: " + p);
            Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
            return "Opened: " + p;
        }

        // ================= [C06] Bestanden =================

        // Een pad: omgevingsvariabelen, ~ en bekende mappen (Bureaublad, Documenten, ...). Anders vanuit je eigen map.
        public static string Pad(string pad)
        {
            pad = Environment.ExpandEnvironmentVariables((pad ?? "").Trim().Trim('"'));
            if (pad.Length == 0) throw new OpdrachtFout("No path given.");
            string thuis = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (pad == "~" || pad.StartsWith("~\\") || pad.StartsWith("~/")) pad = thuis + pad.Substring(1);
            if (!Path.IsPathRooted(pad))
            {
                string eerste = pad.Split('\\', '/')[0];
                string rest = pad.Length > eerste.Length ? pad.Substring(eerste.Length + 1) : "";
                string bekend = BekendeMap(eerste);
                pad = bekend != null ? Path.Combine(bekend, rest) : Path.Combine(thuis, pad);
            }
            return Path.GetFullPath(pad);
        }

        static string BekendeMap(string naam)
        {
            switch (naam.ToLowerInvariant())
            {
                case "desktop": case "bureaublad": return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                case "documents": case "documenten": case "mijn documenten": return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                case "downloads": return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                case "music": case "muziek": return Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
                case "pictures": case "afbeeldingen": return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                case "videos": case "video's": return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                default: return null;
            }
        }

        public static string BekendeMappen()
        {
            return "Desktop: " + BekendeMap("desktop") + "\r\nDocuments: " + BekendeMap("documents") + "\r\nDownloads: " + BekendeMap("downloads")
                 + "\r\nMusic: " + BekendeMap("music") + "\r\nPictures: " + BekendeMap("pictures") + "\r\nVideos: " + BekendeMap("videos")
                 + "\r\nUser folder: " + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        static string Grootte(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
            return (b / 1073741824.0).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
        }

        static string Bestanden(string map, string patroon)
        {
            string p = Pad(map);
            if (!Directory.Exists(p)) throw new OpdrachtFout("Folder not found: " + p);
            var sb = new StringBuilder("Folder " + p + "\r\n");
            int n = 0;
            foreach (string d in Directory.GetDirectories(p).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
            {
                var di = new DirectoryInfo(d);
                if ((di.Attributes & FileAttributes.Hidden) != 0) continue;
                sb.Append("[folder] ").Append(di.Name).Append("\r\n");
                if (++n >= 300) break;
            }
            foreach (string f in Directory.GetFiles(p, string.IsNullOrEmpty(patroon) ? "*" : patroon).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
            {
                if (n >= 300) { sb.Append("... (more)\r\n"); break; }
                var fi = new FileInfo(f);
                if ((fi.Attributes & FileAttributes.Hidden) != 0) continue;
                sb.Append(fi.Name).Append("  (").Append(Grootte(fi.Length)).Append(", ").Append(fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm")).Append(")\r\n");
                n++;
            }
            return n == 0 ? "The folder " + p + " is empty." : sb.ToString();
        }

        static string ZoekBestanden(string map, string naam)
        {
            string p = Pad(string.IsNullOrWhiteSpace(map) ? "~" : map);
            if (!Directory.Exists(p)) throw new OpdrachtFout("Folder not found: " + p);
            if (naam.Trim().Length == 0) throw new OpdrachtFout("No name given.");
            var gevonden = new List<string>();
            var stapel = new Stack<string>();
            stapel.Push(p);
            DateTime grens = DateTime.Now.AddSeconds(25);
            while (stapel.Count > 0 && gevonden.Count < 100 && DateTime.Now < grens)
            {
                string d = stapel.Pop();
                try
                {
                    foreach (string f in Directory.GetFileSystemEntries(d))
                    {
                        string n = Path.GetFileName(f);
                        if (n.IndexOf(naam, StringComparison.CurrentCultureIgnoreCase) >= 0) gevonden.Add(f);
                        if (gevonden.Count >= 100) break;
                    }
                    foreach (string sub in Directory.GetDirectories(d))
                    {
                        var di = new DirectoryInfo(sub);
                        if ((di.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                        stapel.Push(sub);
                    }
                }
                catch { }
            }
            if (gevonden.Count == 0) return "Nothing found with \"" + naam + "\" in " + p + (DateTime.Now >= grens ? " (stopped after 25 seconds)" : "") + ".";
            return string.Join("\r\n", gevonden.ToArray()) + (DateTime.Now >= grens ? "\r\n(stopped after 25 seconds)" : "");
        }

        static readonly string[] TekstSoorten = { ".txt", ".csv", ".md", ".log", ".json", ".xml", ".html", ".htm", ".ini", ".cfg", ".bat", ".ps1", ".cs", ".py", ".js", ".css", ".srt", ".rtf", ".reg", ".yml", ".yaml" };

        public static string LeesBestand(string pad, int offset, int lengte)
        {
            string p = Pad(pad);
            if (!File.Exists(p)) throw new OpdrachtFout("File not found: " + p);
            string ext = Path.GetExtension(p).ToLowerInvariant();
            string tekst;
            if (ext == ".docx")
            {
                using (ZipArchive z = ZipFile.OpenRead(p))
                {
                    ZipArchiveEntry e = z.GetEntry("word/document.xml");
                    if (e == null) throw new OpdrachtFout("This Word file has no text.");
                    string xml;
                    using (var r = new StreamReader(e.Open(), Encoding.UTF8)) xml = r.ReadToEnd();
                    xml = Regex.Replace(xml, @"</w:p>", "\r\n");
                    xml = Regex.Replace(xml, @"<w:tab/>", "\t");
                    tekst = System.Net.WebUtility.HtmlDecode(Regex.Replace(xml, @"<[^>]+>", ""));
                }
            }
            else if (ext == ".xlsx" || ext == ".xlsm") tekst = Commander.LeesExcel(p);
            else if (ext == ".pdf") tekst = Commander.LeesPdf(p);
            else if (IsTekst(p)) tekst = File.ReadAllText(p);
            else throw new OpdrachtFout("This is not a text file (" + ext + "); use open_file to open it in its program.");

            // Een stuk: vanaf regel offset, lengte regels (negatief = vanaf het eind)
            if (offset != 0 || lengte > 0)
            {
                string[] regels = tekst.Replace("\r\n", "\n").Split('\n');
                int van = offset < 0 ? Math.Max(0, regels.Length + offset) : Math.Min(offset, regels.Length);
                int aantal = lengte > 0 ? Math.Min(lengte, regels.Length - van) : regels.Length - van;
                tekst = "Lines " + (van + 1) + " to " + (van + aantal) + " of " + regels.Length + ":\r\n" + string.Join("\r\n", regels, van, aantal);
            }
            if (tekst.Length > 20000) tekst = tekst.Substring(0, 20000) + "\r\n... (cut off after 20000 characters; use offset and length to read further)";
            return tekst.Length == 0 ? "The file is empty." : tekst;
        }

        public static bool IsTekst(string p)
        {
            string ext = Path.GetExtension(p).ToLowerInvariant();
            if (Array.IndexOf(TekstSoorten, ext) >= 0) return true;
            return !IsBinair(p);
        }

        static bool IsBinair(string p)
        {
            try
            {
                byte[] b = new byte[4096];
                int n;
                using (var f = File.OpenRead(p)) n = f.Read(b, 0, b.Length);
                for (int i = 0; i < n; i++) if (b[i] == 0) return true;
                return false;
            }
            catch { return true; }
        }

        static string SchrijfBestand(Gegevens g)
        {
            string p = Pad(g.S("path"));
            string map = Path.GetDirectoryName(p);
            if (!Directory.Exists(map)) Directory.CreateDirectory(map);
            if (g.B("append")) File.AppendAllText(p, g.S("text"), new UTF8Encoding(!File.Exists(p)));
            else File.WriteAllText(p, g.S("text"), new UTF8Encoding(true));
            return (g.B("append") ? "Added to " : "Written: ") + p;
        }

        static string Kopieer(string van, string naar, bool verplaats)
        {
            string a = Pad(van), b = Pad(naar);
            bool isMap = Directory.Exists(a);
            if (!isMap && !File.Exists(a)) throw new OpdrachtFout("Not found: " + a);
            if (Directory.Exists(b)) b = Path.Combine(b, Path.GetFileName(a.TrimEnd('\\')));
            if (File.Exists(b) || Directory.Exists(b)) throw new OpdrachtFout("Already exists: " + b + ". Choose another name, or delete it first.");
            if (verplaats)
            {
                if (isMap) Microsoft.VisualBasic.FileIO.FileSystem.MoveDirectory(a, b);
                else Microsoft.VisualBasic.FileIO.FileSystem.MoveFile(a, b);
                return "Moved to " + b;
            }
            if (isMap) Microsoft.VisualBasic.FileIO.FileSystem.CopyDirectory(a, b);
            else File.Copy(a, b);
            return "Copied to " + b;
        }

        static string Verwijder(string pad)
        {
            string p = Pad(pad);
            if (p.TrimEnd('\\').Length <= 3) throw new OpdrachtFout("A whole drive cannot be deleted.");
            var verboden = new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                   Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
            foreach (string v in verboden)
                if (!string.IsNullOrEmpty(v) && string.Equals(p.TrimEnd('\\'), v.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    throw new OpdrachtFout("This folder may not be deleted: " + p);
            var ui = Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs;
            var prul = Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin;
            if (Directory.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p, ui, prul);
            else if (File.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, ui, prul);
            else throw new OpdrachtFout("Not found: " + p);
            return "Moved to the Recycle Bin: " + p;
        }

        // ================= [C07] Geluid, media, klembord, systeem, PowerShell, aan/uit =================

        static string Volume(Gegevens g)
        {
            string doe = g.S("do").ToLowerInvariant();
            ushort vk = doe == "up" ? (ushort)0xAF : doe == "down" ? (ushort)0xAE : doe == "mute" ? (ushort)0xAD : (ushort)0;
            if (vk == 0) throw new OpdrachtFout("\"do\" must be up, down or mute.");
            int keer = vk == 0xAD ? 1 : Math.Max(1, Math.Min(50, g.I("steps", 5)));
            for (int i = 0; i < keer; i++) { Win32.Stuur(new[] { Win32.Toets(vk, false, true), Win32.Toets(vk, true, true) }); Thread.Sleep(30); }
            return doe == "mute" ? "Mute switched." : "Volume " + doe + " " + (keer * 2) + " percent.";
        }

        static string Media(string doe)
        {
            ushort vk;
            switch (doe.ToLowerInvariant())
            {
                case "play_pause": case "play": case "pause": vk = 0xB3; break;
                case "next": vk = 0xB0; break;
                case "previous": vk = 0xB1; break;
                case "stop": vk = 0xB2; break;
                default: throw new OpdrachtFout("\"do\" must be play_pause, next, previous or stop.");
            }
            Win32.Stuur(new[] { Win32.Toets(vk, false, true), Win32.Toets(vk, true, true) });
            return "Media key sent: " + doe;
        }

        static string LeesKlembord()
        {
            string t = InSta(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
            if (t == null) return "There is no text on the clipboard.";
            return t.Length > 20000 ? t.Substring(0, 20000) + "\r\n... (cut off)" : t;
        }

        static string ZetKlembord(string tekst)
        {
            if (tekst.Length == 0) throw new OpdrachtFout("No text given.");
            InSta(() => { Clipboard.SetText(tekst); return true; });
            return "Text is on the clipboard.";
        }

        static string Systeem()
        {
            var sb = new StringBuilder();
            sb.Append("Now: ").Append(DateTime.Now.ToString("dddd d MMMM yyyy HH:mm", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("Windows: ").Append(WindowsNaam()).Append("\r\n");
            sb.Append("Computer: ").Append(Environment.MachineName).Append(", user ").Append(Environment.UserName).Append("\r\n");
            sb.Append("Running for: ").Append(TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue).ToString(@"d\.hh\:mm")).Append(" (days.hours:minutes)\r\n");
            try
            {
                PowerStatus ps = SystemInformation.PowerStatus;
                if (ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery)
                    sb.Append("Battery: ").Append((int)(ps.BatteryLifePercent * 100)).Append("%").Append(ps.PowerLineStatus == PowerLineStatus.Online ? ", charger connected" : ", on battery").Append("\r\n");
            }
            catch { }
            var m = new Win32.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Win32.MEMORYSTATUSEX)) };
            if (Win32.GlobalMemoryStatusEx(ref m)) sb.Append("Memory: ").Append(Grootte((long)m.ullAvailPhys)).Append(" free of ").Append(Grootte((long)m.ullTotalPhys)).Append("\r\n");
            foreach (DriveInfo d in DriveInfo.GetDrives())
                try { if (d.IsReady) sb.Append("Drive ").Append(d.Name).Append(" ").Append(d.VolumeLabel).Append(": ").Append(Grootte(d.AvailableFreeSpace)).Append(" free of ").Append(Grootte(d.TotalSize)).Append(" (").Append(d.DriveType).Append(")\r\n"); }
                catch { }
            IntPtr h = Doel();
            sb.Append("User's window: ").Append(h == IntPtr.Zero ? "(none)" : Win32.Titel(h)).Append("\r\n");
            return sb.ToString();
        }

        public static string WindowsNaam()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string naam = k.GetValue("ProductName") as string ?? "Windows";
                    int bouw;
                    int.TryParse(k.GetValue("CurrentBuildNumber") as string, out bouw);
                    if (bouw >= 22000) naam = naam.Replace("Windows 10", "Windows 11");
                    return naam + " " + (k.GetValue("DisplayVersion") as string ?? "") + " (build " + bouw + ")";
                }
            }
            catch { return Environment.OSVersion.ToString(); }
        }

        static string PowerShell(string opdracht)
        {
            if (opdracht.Trim().Length == 0) throw new OpdrachtFout("No command given.");
            string volledig = "[Console]::OutputEncoding = [Text.Encoding]::UTF8; $ProgressPreference = 'SilentlyContinue'; " + opdracht;
            string gecodeerd = Convert.ToBase64String(Encoding.Unicode.GetBytes(volledig));
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + gecodeerd)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (Process p = Process.Start(psi))
            {
                var uit = new StringBuilder();
                var fout = new StringBuilder();
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (uit) uit.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (fout) fout.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } return "Stopped after 2 minutes. Output so far:\r\n" + Kort2(uit.ToString()); }
                p.WaitForExit();
                string r = "Exit code " + p.ExitCode + ".\r\n" + Kort2(uit.ToString());
                if (fout.Length > 0) r += "\r\nErrors:\r\n" + Kort2(fout.ToString());
                return r;
            }
        }

        static string Kort2(string s) { return s.Length > 10000 ? s.Substring(0, 10000) + "\r\n... (cut off)" : s; }

        static string AanUitTekst(string doe)
        {
            switch (doe.ToLowerInvariant())
            {
                case "lock": return T("De computer vergrendelen", "Lock the computer");
                case "sign_out": return T("Afmelden (niet opgeslagen werk gaat verloren)", "Sign out (unsaved work is lost)");
                case "sleep": return T("De computer in slaapstand zetten", "Put the computer to sleep");
                case "restart": return T("De computer opnieuw opstarten (niet opgeslagen werk gaat verloren)", "Restart the computer (unsaved work is lost)");
                case "shutdown": return T("De computer uitzetten (niet opgeslagen werk gaat verloren)", "Shut down the computer (unsaved work is lost)");
                default: return T("Aan/uit: ", "Power: ") + doe;
            }
        }

        static string AanUit(string doe)
        {
            switch (doe.ToLowerInvariant())
            {
                case "lock": Win32.LockWorkStation(); return "Locked.";
                case "sign_out": Process.Start(new ProcessStartInfo("shutdown.exe", "/l") { CreateNoWindow = true, UseShellExecute = false }); return "Signing out.";
                case "sleep": Application.SetSuspendState(PowerState.Suspend, false, false); return "The computer went to sleep and woke up again.";
                case "restart": Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 10") { CreateNoWindow = true, UseShellExecute = false }); return "Restarting in 10 seconds.";
                case "shutdown": Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 10") { CreateNoWindow = true, UseShellExecute = false }); return "Shutting down in 10 seconds.";
                default: throw new OpdrachtFout("\"do\" must be lock, sign_out, sleep, restart or shutdown.");
            }
        }
    }
}
