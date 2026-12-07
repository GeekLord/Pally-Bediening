// =====================================================================
//  Pally Bediening - het hoofdvenster
//  Gemaakt door Jaap Wortel
//
//  [H01] Menubalk: Bestand, Pally, WhatsApp, Instellingen, Help
//  [H02] Het gesprek (alleen lezen), het vak Bericht aan Pally (Enter = versturen, Shift+Enter = nieuwe regel),
//        de knoppen Versturen en Stop. Escape = stop.
//  [H03] Vragen gaan één voor één (hier getypt of via WhatsApp), op een eigen draad: het venster blijft vlot.
//  [H04] Ctrl+Alt+P haalt het venster overal vandaan naar voren.
//  [H05] Het programma houdt bij in welk venster je het laatst was: daar gaan toetsen en typen naartoe.
// =====================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using static PallyBediening.Taal;

namespace PallyBediening
{
    class HoofdVenster : Form
    {
        readonly Pally pally = new Pally();
        readonly Gesprek gesprek;
        readonly TextBox gesprekVak, invoer;
        readonly Button versturen, stop;
        readonly Label toestand;
        readonly System.Windows.Forms.Timer vensterKijker;
        readonly Queue<KeyValuePair<string, Bron>> wachtrij = new Queue<KeyValuePair<string, Bron>>();
        readonly AutoResetEvent nieuwWerk = new AutoResetEvent(false);
        volatile bool bezig, afsluiten;
        ToolStripMenuItem menuAfstandAan, menuBesturen, menuTerug, menuWindows;
        readonly List<ToolStripMenuItem> toestemmingKeuzes = new List<ToolStripMenuItem>(), afstandKeuzes = new List<ToolStripMenuItem>(), intervalKeuzes = new List<ToolStripMenuItem>();
        readonly bool demo;

        static readonly Color Achter = Color.FromArgb(246, 247, 251), Kaart = Color.White, Accent = Color.FromArgb(37, 99, 235), Zacht = Color.FromArgb(90, 98, 112);

        public HoofdVenster(bool klein, bool demo)
        {
            this.demo = demo;
            Text = "Pally Bediening";
            AccessibleName = "Pally Bediening";
            Font = new Font("Segoe UI", 11f);
            MinimumSize = new Size(720, 520);
            Size = new Size(1000, 720);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            bool hoogContrast = SystemInformation.HighContrast;
            if (!hoogContrast) BackColor = Achter;

            gesprek = new Gesprek(pally);

            // [H01] De menubalk
            var menu = new MenuStrip { AccessibleName = T("Menubalk", "Menu bar") };
            MainMenuStrip = menu;
            MaakMenu(menu);

            // [H02] Het gesprek, het invoervak en de knoppen
            var tabel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(18, 12, 18, 12) };
            tabel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tabel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tabel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tabel.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
            tabel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lGesprek = new Label { Text = T("&Gesprek", "&Conversation"), AutoSize = true, Margin = new Padding(0, 4, 0, 4), Font = new Font("Segoe UI Semibold", 11f) };
            gesprekVak = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, TabIndex = 4,
                AccessibleName = T("Gesprek", "Conversation"), BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 12f)
            };
            if (!hoogContrast) { gesprekVak.BackColor = Kaart; }
            var lInvoer = new Label { Text = T("&Bericht aan Pally", "&Message to Pally"), AutoSize = true, Margin = new Padding(0, 10, 0, 4), Font = new Font("Segoe UI Semibold", 11f) };
            invoer = new TextBox
            {
                Multiline = true, AcceptsReturn = false, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, TabIndex = 1,
                AccessibleName = T("Bericht aan Pally", "Message to Pally"),
                AccessibleDescription = T("Enter verstuurt, Shift+Enter is een nieuwe regel.", "Enter sends, Shift+Enter starts a new line."),
                BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 12f)
            };
            invoer.KeyDown += InvoerToets;

            var knoppen = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 8, 0, 0) };
            versturen = Knop(T("&Versturen", "&Send"), 2, true);
            versturen.Click += delegate { Verstuur(); };
            stop = Knop(T("S&top", "S&top"), 3, false);
            stop.Click += delegate { Stop(); };
            toestand = new Label { AutoSize = true, Margin = new Padding(16, 14, 0, 0), ForeColor = hoogContrast ? SystemColors.ControlText : Zacht };
            knoppen.Controls.AddRange(new Control[] { versturen, stop, toestand });

            tabel.Controls.Add(lGesprek, 0, 0);
            tabel.Controls.Add(gesprekVak, 0, 1);
            tabel.Controls.Add(lInvoer, 0, 2);
            tabel.Controls.Add(invoer, 0, 3);
            tabel.Controls.Add(knoppen, 0, 4);
            Controls.Add(tabel);
            Controls.Add(menu);

            // Het gesprek laat zien wat er gebeurt
            gesprek.Toon = (wie, tekst) => OpUi(() => Voeg(wie, tekst, true));
            gesprek.Melding = tekst => OpUi(() => { toestand.Text = tekst; Schermlezer.Meld(this, tekst); });
            gesprek.VraagToestemming = (actie, g) =>
            {
                Keuze k = Keuze.Nee;
                Invoke((Action)(() =>
                {
                    NaarVoren();
                    k = ToestemmingVenster.Vraag(this, actie, g);
                }));
                return k;
            };

            // [H05] Bijhouden in welk venster je het laatst was
            vensterKijker = new System.Windows.Forms.Timer { Interval = 400 };
            vensterKijker.Tick += delegate
            {
                IntPtr h = Win32.GetForegroundWindow();
                if (h != IntPtr.Zero && !Computer.IsEigen(h) && Win32.Titel(h).Length > 0) Computer.VorigVenster = h;
            };
            vensterKijker.Start();

            var werker = new Thread(Werk) { IsBackground = true, Name = "Gesprek" };
            werker.SetApartmentState(ApartmentState.MTA);
            werker.Start();

            if (klein) WindowState = FormWindowState.Minimized;
            Shown += delegate
            {
                invoer.Focus();
                if (demo) { Demo(); return; }
                Welkom();
            };
            FormClosing += Sluiten;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && bezig) { Stop(); e.Handled = true; e.SuppressKeyPress = true; } };
            PasToestandAan();
        }

        Button Knop(string tekst, int tab, bool hoofd)
        {
            var b = new Button { Text = tekst, AutoSize = true, MinimumSize = new Size(130, 42), Padding = new Padding(14, 4, 14, 4), TabIndex = tab, Margin = new Padding(0, 0, 10, 0), Cursor = Cursors.Hand };
            if (!SystemInformation.HighContrast)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = hoofd ? Accent : Kaart;
                b.ForeColor = hoofd ? Color.White : Color.FromArgb(20, 24, 33);
                b.FlatAppearance.BorderColor = hoofd ? Accent : Color.FromArgb(200, 205, 215);
                b.Enter += delegate { b.FlatAppearance.BorderSize = 3; b.FlatAppearance.BorderColor = Color.FromArgb(15, 23, 42); };
                b.Leave += delegate { b.FlatAppearance.BorderSize = 1; b.FlatAppearance.BorderColor = hoofd ? Accent : Color.FromArgb(200, 205, 215); };
            }
            return b;
        }

        // ----- [H01] Het menu -----
        ToolStripMenuItem Regel(ToolStripMenuItem ouder, string tekst, Action doe, Keys toetsen = Keys.None)
        {
            var r = new ToolStripMenuItem(tekst);
            if (toetsen != Keys.None) r.ShortcutKeys = toetsen;
            r.Click += delegate { doe(); };
            ouder.DropDownItems.Add(r);
            return r;
        }

        void MaakMenu(MenuStrip menu)
        {
            var bestand = new ToolStripMenuItem(T("&Bestand", "&File"));
            Regel(bestand, T("&Nieuw gesprek", "&New conversation"), NieuwGesprek, Keys.Control | Keys.N);
            Regel(bestand, T("Gesprek &opslaan...", "&Save conversation..."), GesprekOpslaan, Keys.Control | Keys.S);
            bestand.DropDownItems.Add(new ToolStripSeparator());
            Regel(bestand, T("&Afsluiten", "E&xit"), Close);

            var pMenu = new ToolStripMenuItem("&Pally");
            Regel(pMenu, T("&Koppelen met Pally...", "&Link to Pally..."), Koppelen);
            Regel(pMenu, T("&Is Pally gekoppeld?", "&Is Pally linked?"), () => Zeg(Pally.Gekoppeld
                ? T("Ja, Pally is gekoppeld.", "Yes, Pally is linked.") : T("Nee, Pally is nog niet gekoppeld. Kies in het menu Pally: Koppelen met Pally.", "No, Pally isn't linked yet. In the Pally menu, choose Link to Pally.")));
            Regel(pMenu, T("&Ontkoppelen", "&Unlink"), Ontkoppelen);
            pMenu.DropDownItems.Add(new ToolStripSeparator());
            Regel(pMenu, T("&Stop (Escape)", "&Stop (Escape)"), Stop);

            var wMenu = new ToolStripMenuItem("&WhatsApp");
            menuAfstandAan = Regel(wMenu, T("Opdrachten uit WhatsApp &uitvoeren", "&Carry out requests from WhatsApp"), WisselAfstand);
            Regel(wMenu, T("&Nu bij Pally kijken", "Check with Pally &now"), () =>
            {
                if (!OpAfstand.Aan) { Zeg(T("Zet eerst aan: Opdrachten uit WhatsApp uitvoeren.", "First switch on: Carry out requests from WhatsApp.")); return; }
                OpAfstand.LaatstGekeken = DateTime.MinValue; nieuwWerk.Set(); Zeg(T("Ik kijk bij Pally.", "Checking with Pally."));
            });
            var hoeVaak = new ToolStripMenuItem(T("&Hoe vaak kijken", "&How often to check"));
            foreach (int sec in new[] { 30, 60, 120, 300 })
            {
                int waarde = sec;
                var r = Regel(hoeVaak, sec < 60 ? T("Elke &30 seconden", "Every &30 seconds") : sec == 60 ? T("Elke &minuut (standaard)", "Every &minute (default)") : T("Elke &", "Every &") + (sec / 60) + T(" minuten", " minutes"),
                    () => { Instellingen.Zet("afstandinterval", waarde.ToString()); PasToestandAan(); Zeg(T("Ingesteld.", "Done.")); });
                r.Tag = waarde.ToString();
                intervalKeuzes.Add(r);
            }
            wMenu.DropDownItems.Add(hoeVaak);
            Regel(wMenu, T("&Bericht voor Pally kopiëren", "&Copy the message for Pally"), () =>
            {
                Clipboard.SetText(OpAfstand.BerichtVoorPally());
                Zeg(T("Het bericht staat op het klembord. Plak het in WhatsApp in je chat met Pally en verstuur het. Dat hoeft maar één keer.", "The message is on the clipboard. Paste it in WhatsApp in your chat with Pally and send it. You only need to do this once."));
            });

            var iMenu = new ToolStripMenuItem(T("&Instellingen", "&Settings"));
            var toestemming = new ToolStripMenuItem(T("&Toestemming vragen", "Ask &permission"));
            foreach (var k in new[] {
                new[] { "altijd", T("&Altijd, ook voor kijken", "&Always, also for looking") },
                new[] { "wijzigingen", T("Als Pally iets wil &doen (standaard)", "When Pally wants to &do something (default)") },
                new[] { "gevaarlijk", T("Alleen bij &gevaarlijke dingen (PowerShell, afsluiten)", "Only for &dangerous things (PowerShell, shut down)") },
                new[] { "nooit", T("&Nooit", "&Never") } })
            {
                string waarde = k[0];
                var r = Regel(toestemming, k[1], () => { Instellingen.Zet("toestemming", waarde); PasToestandAan(); Zeg(T("Ingesteld.", "Done.")); });
                r.Tag = waarde;
                toestemmingKeuzes.Add(r);
            }
            iMenu.DropDownItems.Add(toestemming);
            var afstand = new ToolStripMenuItem(T("Wat mag &via WhatsApp", "What's allowed &via WhatsApp"));
            foreach (var k in new[] {
                new[] { "lezen", T("Alleen &kijken", "Only &looking") },
                new[] { "wijzigingen", T("Kijken en &doen, niet de gevaarlijke dingen (standaard)", "Looking and &doing, not the dangerous things (default)") },
                new[] { "alles", T("&Alles, ook PowerShell en afsluiten", "&Everything, also PowerShell and shut down") } })
            {
                string waarde = k[0];
                var r = Regel(afstand, k[1], () => { Instellingen.Zet("afstandtoestemming", waarde); PasToestandAan(); Zeg(T("Ingesteld.", "Done.")); });
                r.Tag = waarde;
                afstandKeuzes.Add(r);
            }
            iMenu.DropDownItems.Add(afstand);
            menuBesturen = Regel(iMenu, T("Pally mag de computer &besturen", "Pally may &control the computer"), () => { Instellingen.Zet("besturen", !Instellingen.Aan("besturen", true)); PasToestandAan(); });
            menuTerug = Regel(iMenu, T("Na een antwoord &terug naar dit venster", "After an answer, come &back to this window"), () => { Instellingen.Zet("terug", !Instellingen.Aan("terug", true)); PasToestandAan(); });
            menuWindows = Regel(iMenu, T("&Starten met Windows", "Start with &Windows"), WisselWindows);
            var taal = new ToolStripMenuItem("T&aal / Language");
            Regel(taal, "&Nederlands", () => KiesTaal("nl"));
            Regel(taal, "&English", () => KiesTaal("en"));
            iMenu.DropDownItems.Add(taal);

            var help = new ToolStripMenuItem("&Help");
            Regel(help, T("&Handleiding", "&Manual"), () => TekstVenster.Toon(this, T("Handleiding", "Manual"), Programma.Bron(T("handleiding.txt", "manual.txt"))), Keys.F1);
            Regel(help, T("&Wat Pally heeft gedaan (logboek)", "&What Pally has done (log)"), () =>
            {
                string t = "";
                try { t = File.Exists(Logboek.Pad) ? File.ReadAllText(Logboek.Pad) : T("Het logboek is nog leeg.", "The log is still empty."); } catch (Exception ex) { t = ex.Message; }
                if (t.Length > 200000) t = t.Substring(t.Length - 200000);
                TekstVenster.Toon(this, T("Logboek", "Log"), t, true);
            });
            Regel(help, T("Wij&zigingen", "&Changes"), () => TekstVenster.Toon(this, T("Wijzigingen", "Changes"), Programma.Bron(T("wijzigingen.txt", "changelog.txt"))));
            Regel(help, T("&Privacyverklaring", "&Privacy statement"), () => TekstVenster.Toon(this, T("Privacyverklaring", "Privacy statement"), Programma.Bron(T("privacy.txt", "privacy-en.txt"))));
            Regel(help, T("&Over Pally Bediening", "&About Pally Bediening"), () => MessageBox.Show(this,
                "Pally Bediening " + Programma.Versie + "\r\n" + T("Gemaakt door Jaap Wortel.", "Made by Jaap Wortel.") + "\r\n\r\n" + Pally.Verklaring,
                T("Over Pally Bediening", "About Pally Bediening"), MessageBoxButtons.OK, MessageBoxIcon.Information));

            menu.Items.AddRange(new ToolStripItem[] { bestand, pMenu, wMenu, iMenu, help });
        }

        void PasToestandAan()
        {
            string t = Instellingen.Lees("toestemming", "wijzigingen");
            foreach (var r in toestemmingKeuzes) r.Checked = (string)r.Tag == t;
            string a = Instellingen.Lees("afstandtoestemming", "wijzigingen");
            foreach (var r in afstandKeuzes) r.Checked = (string)r.Tag == a;
            menuAfstandAan.Checked = OpAfstand.Aan;
            foreach (var r in intervalKeuzes) r.Checked = (string)r.Tag == OpAfstand.Interval.ToString();
            menuBesturen.Checked = Instellingen.Aan("besturen", true);
            menuTerug.Checked = Instellingen.Aan("terug", true);
            menuWindows.Checked = Opstarten.Aan();
        }

        // ----- [H02] Versturen -----
        void InvoerToets(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !e.Shift && !e.Control && !e.Alt) { e.SuppressKeyPress = true; Verstuur(); }
            else if (e.KeyCode == Keys.Enter && e.Shift) { e.SuppressKeyPress = true; invoer.SelectedText = "\r\n"; }
        }

        void Verstuur()
        {
            string tekst = invoer.Text.Trim();
            if (tekst.Length == 0) { Zeg(T("Typ eerst je bericht aan Pally.", "Type your message to Pally first.")); invoer.Focus(); return; }
            if (!Pally.Gekoppeld)
            {
                Zeg(T("Pally is nog niet gekoppeld. Kies in het menu Pally: Koppelen met Pally. Je bericht blijft staan.", "Pally isn't linked yet. In the Pally menu, choose Link to Pally. Your message stays in the box."));
                return;
            }
            invoer.Clear();
            Voeg(T("Jij", "You"), tekst, false);
            VoegToe(tekst, Bron.Hier);
            invoer.Focus();
        }

        void VoegToe(string tekst, Bron bron)
        {
            lock (wachtrij) wachtrij.Enqueue(new KeyValuePair<string, Bron>(tekst, bron));
            nieuwWerk.Set();
            if (bezig) Zeg(T("Ik doe dit als Pally klaar is met de vorige vraag.", "I'll do this when Pally has finished the previous question."));
        }

        // [H03] Eén voor één afhandelen. Is er niets te doen, dan (als het aan staat) bij Pally kijken of er
        // opdrachten uit WhatsApp zijn [A01].
        void Werk()
        {
            while (!afsluiten)
            {
                nieuwWerk.WaitOne(1000);
                while (!afsluiten)
                {
                    KeyValuePair<string, Bron> v;
                    lock (wachtrij) { if (wachtrij.Count == 0) break; v = wachtrij.Dequeue(); }
                    Behandel(v.Key, v.Value);
                }
                if (!afsluiten && OpAfstand.Tijd) KijkBijPally();
            }
        }

        void KijkBijPally()
        {
            OpAfstand.VergeetOud();
            OpAfstand.LaatstGekeken = DateTime.Now;
            List<string> taken;
            try
            {
                string antwoord = pally.Stuur(OpAfstand.Vraag(), () => afsluiten, null);
                taken = OpAfstand.Lees(antwoord);
                OpAfstand.Toestand = T("Laatst bij Pally gekeken om ", "Last checked with Pally at ") + DateTime.Now.ToString("HH:mm") + ".";
            }
            catch (GeenToegangMeer ex) { OpUi(() => Voeg("Computer", ex.Message, true)); return; }
            catch (Exception ex)
            {
                OpAfstand.Toestand = T("Bij Pally kijken lukte niet: ", "Checking with Pally failed: ") + ex.Message;
                Logboek.Schrijf("WhatsApp: bij Pally kijken lukte niet: " + ex.Message);
                return;
            }
            foreach (string taak in taken)
            {
                string t = taak;
                OpUi(() => Voeg("WhatsApp", t, true));
                Behandel(t, Bron.OpAfstand);
            }
        }

        void Behandel(string vraag, Bron bron)
        {
            bezig = true;
            OpUi(() => { stop.Enabled = true; });
            string antwoord = null;
            try { antwoord = gesprek.Vraag(vraag, bron); }
            catch (GeenToegangMeer ex) { antwoord = ex.Message; OpUi(() => Voeg("Computer", ex.Message, true)); }
            catch (Exception ex) { antwoord = T("Dat lukte niet met Pally. ", "That didn't work with Pally. ") + ex.Message; string a = antwoord; OpUi(() => Voeg("Computer", a, true)); Logboek.Fout("Gesprek", ex); }
            if (antwoord == null) OpUi(() => Voeg("Computer", T("Gestopt.", "Stopped."), true));
            if (bron == Bron.OpAfstand)
            {
                // Pally vertellen hoe het ging, zodat Pally het in WhatsApp kan zeggen.
                try { pally.Stuur(OpAfstand.Klaar(vraag, antwoord, gesprek.Gedaan), () => afsluiten, null); }
                catch (Exception ex) { Logboek.Fout("Resultaat aan Pally", ex); }
            }
            bezig = false;
            OpUi(() =>
            {
                stop.Enabled = false;
                toestand.Text = "";
                if (bron == Bron.Hier && Instellingen.Aan("terug", true)) { NaarVoren(); invoer.Focus(); }
            });
        }

        void Stop()
        {
            if (!bezig) { Zeg(T("Pally is nu niet bezig.", "Pally isn't busy right now.")); return; }
            gesprek.Stoppen = true;
            lock (wachtrij) wachtrij.Clear();
            Zeg(T("Ik stop. Pally doet niets meer op de computer.", "Stopping. Pally won't do anything more on the computer."));
        }

        // Een regel in het gesprek, en (als het van Pally of de computer komt) voorlezen.
        void Voeg(string wie, string tekst, bool voorlezen)
        {
            string regel = wie + ": " + tekst.Replace("\r\n", "\n").Replace("\n", "\r\n");
            gesprekVak.AppendText((gesprekVak.TextLength > 0 ? "\r\n\r\n" : "") + regel);
            if (voorlezen) Schermlezer.Meld(this, regel);
        }

        void Zeg(string tekst)
        {
            toestand.Text = tekst;
            if (!Schermlezer.Meld(this, tekst)) MessageBox.Show(this, tekst, "Pally Bediening");
        }

        void OpUi(Action a)
        {
            if (afsluiten || IsDisposed) return;
            try { if (InvokeRequired) BeginInvoke(a); else a(); } catch { }
        }

        public void NaarVoren()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Show();
            Activate();
            Computer.ZetVoor(Handle);
            if (Win32.GetForegroundWindow() != Handle) Win32.FlashWindow(Handle, true);
        }

        // Iets dat even duurt op de achtergrond, met het antwoord in het gesprek.
        void Achtergrond(Func<string> f)
        {
            Zeg(T("Even geduld.", "Please wait."));
            var t = new Thread(() =>
            {
                string uit;
                try { uit = f(); } catch (Exception ex) { uit = ex.Message; }
                OpUi(() => { Voeg("Computer", uit, true); PasToestandAan(); });
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        // ----- Pally koppelen -----
        void Koppelen()
        {
            if (bezig) { Zeg(T("Wacht tot Pally klaar is.", "Wait until Pally is done.")); return; }
            if (MessageBox.Show(this, Pally.Verklaring + "\r\n\r\n" + T("Je hebt hiervoor een eigen Pally-account nodig. Je browser opent zo de pagina van Pally. Volg de stappen daar. Geeft Pally je een code die begint met PALLY? Stuur die code dan binnen 10 minuten in je Pally-chat in WhatsApp. Daarna zegt de browser: Gekoppeld met Pally. Ga dan terug naar Pally Bediening.\r\n\r\nNu koppelen?",
                "You need your own Pally account for this. Your browser will open the Pally page. Follow the steps there. If Pally gives you a code starting with PALLY, send it in your Pally chat in WhatsApp within 10 minutes. Then the browser says: Linked to Pally. Go back to Pally Bediening.\r\n\r\nLink now?"),
                T("Koppelen met Pally", "Link to Pally"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            bezig = true;
            gesprek.Stoppen = false;
            stop.Enabled = true;
            var t = new Thread(() =>
            {
                string uit;
                try { uit = pally.Koppel(() => gesprek.Stoppen); }
                catch (Exception ex) { uit = T("Koppelen met Pally is niet gelukt. ", "Linking to Pally didn't work. ") + ex.Message; }
                bezig = false;
                OpUi(() => { stop.Enabled = false; NaarVoren(); Voeg("Computer", uit, true); invoer.Focus(); });
            }) { IsBackground = true };
            t.Start();
        }

        void Ontkoppelen()
        {
            if (!Pally.Gekoppeld) { Zeg(T("Pally is niet gekoppeld.", "Pally isn't linked.")); return; }
            if (MessageBox.Show(this, T("Wil je Pally Bediening loskoppelen van Pally? Het programma wist dan de sleutel van Pally.", "Unlink Pally Bediening from Pally? The program will delete the Pally key."),
                T("Ontkoppelen", "Unlink"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            pally.Ontkoppel();
            Logboek.Schrijf("Ontkoppeld van Pally.");
            Zeg(T("Klaar. Pally Bediening is losgekoppeld van Pally.", "Done. Pally Bediening is unlinked from Pally."));
        }

        // ----- WhatsApp -----
        void WisselAfstand()
        {
            if (!OpAfstand.Aan && !Pally.Gekoppeld) { Zeg(T("Koppel eerst met Pally: menu Pally, Koppelen met Pally.", "First link to Pally: Pally menu, Link to Pally.")); return; }
            bool aan = !OpAfstand.Aan;
            Instellingen.Zet("afstand", aan);
            OpAfstand.LaatstGekeken = DateTime.MinValue;
            PasToestandAan();
            nieuwWerk.Set();
            Zeg(aan ? T("Aan: het programma vraagt Pally elke ", "On: the program asks Pally every ") + OpAfstand.Interval + T(" seconden of je in WhatsApp iets voor je computer hebt gevraagd. Heb je Pally al het bericht gestuurd? Dat staat in het menu WhatsApp, Bericht voor Pally kopiëren.",
                        " seconds whether you asked for something for your computer in WhatsApp. Have you sent Pally the message yet? See the WhatsApp menu, Copy the message for Pally.")
                    : T("Uit: het programma vraagt Pally niet meer om opdrachten uit WhatsApp.", "Off: the program no longer asks Pally for requests from WhatsApp."));
        }

        void WisselWindows()
        {
            bool aan = !Opstarten.Aan();
            string fout = Opstarten.Zet(aan);
            PasToestandAan();
            Zeg(fout ?? (aan ? T("Pally Bediening start nu met Windows, als beheerder, zonder vraag.", "Pally Bediening now starts with Windows, as administrator, without asking.") : T("Pally Bediening start niet meer met Windows.", "Pally Bediening no longer starts with Windows.")));
        }

        // ----- Bestand -----
        void NieuwGesprek()
        {
            if (bezig) Stop();
            gesprekVak.Clear();
            Zeg(T("Nieuw gesprek.", "New conversation."));
            invoer.Focus();
        }

        void GesprekOpslaan()
        {
            using (var d = new SaveFileDialog { Filter = T("Tekstbestand", "Text file") + " (*.txt)|*.txt", FileName = T("Gesprek met Pally ", "Conversation with Pally ") + DateTime.Now.ToString("yyyy-MM-dd HH.mm") + ".txt" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(d.FileName, gesprekVak.Text, new UTF8Encoding(true)); Zeg(T("Opgeslagen.", "Saved.")); }
                catch (Exception ex) { Zeg(T("Opslaan lukte niet: ", "Saving failed: ") + ex.Message); }
            }
        }

        void KiesTaal(string t)
        {
            if (t == Taal.Code) return;
            Instellingen.Zet("taal", t);
            MessageBox.Show(this, t == "en" ? "The program restarts in English." : "Het programma start opnieuw in het Nederlands.", "Pally Bediening");
            afsluiten = true;
            Application.Restart();
        }

        void Welkom()
        {
            string t = T("Welkom bij Pally Bediening. ", "Welcome to Pally Bediening. ")
                     + (Pally.Gekoppeld
                        ? T("Typ in het vak Bericht aan Pally wat je wilt, bijvoorbeeld: open Word en schrijf een brief aan Marie. Druk op Enter.", "Type what you want in the Message to Pally box, for example: open Word and write a letter to Marie. Press Enter.")
                        : T("Koppel eerst met Pally: menu Pally, Koppelen met Pally (Alt+P, K).", "First link to Pally: Pally menu, Link to Pally (Alt+P, L)."))
                     + T(" Met Ctrl+Alt+P haal je dit venster altijd naar voren. F1 is de handleiding.", " Ctrl+Alt+P always brings this window to the front. F1 opens the manual.");
            Voeg("Computer", t, false);
        }

        // Voor de schermafbeelding van de bouwronde: een voorbeeldgesprek (er gaat niets naar Pally).
        void Demo()
        {
            Voeg(T("Jij", "You"), T("Open Kladblok en schrijf een boodschappenlijstje: melk, brood en kaas.", "Open Notepad and write a shopping list: milk, bread and cheese."), false);
            Voeg("Computer", T("Het programma starten: Kladblok", "Start the program: Notepad"), false);
            Voeg("Computer", T("Deze tekst typen: Boodschappen: melk, brood, kaas (in Naamloos - Kladblok)", "Type this text: Shopping: milk, bread, cheese (in Untitled - Notepad)"), false);
            Voeg("Pally", T("Klaar! Kladblok staat open met je boodschappenlijstje. Zal ik het opslaan op je bureaublad?", "Done! Notepad is open with your shopping list. Shall I save it on your desktop?"), false);
            invoer.Text = T("Ja, sla het op als Boodschappen.", "Yes, save it as Shopping.");
            toestand.Text = T("WhatsApp: aan", "WhatsApp: on");
        }

        // ----- [H04] Ctrl+Alt+P -----
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!demo) Win32.RegisterHotKey(Handle, 1, 0x0001 | 0x0002 | 0x4000, (uint)Keys.P);   // Alt + Ctrl, zonder herhalen
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == 1) { NaarVoren(); invoer.Focus(); return; }
            base.WndProc(ref m);
        }

        void Sluiten(object s, FormClosingEventArgs e)
        {
            if (!afsluiten && e.CloseReason == CloseReason.UserClosing && OpAfstand.Aan && !demo)
            {
                if (MessageBox.Show(this, T("Als je Pally Bediening sluit, werken opdrachten uit WhatsApp niet meer tot het weer start. Toch sluiten?",
                                            "If you close Pally Bediening, commands from WhatsApp won't work until it starts again. Close anyway?"),
                    "Pally Bediening", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { e.Cancel = true; return; }
            }
            afsluiten = true;
            gesprek.Stoppen = true;
            nieuwWerk.Set();
            try { Win32.UnregisterHotKey(Handle, 1); } catch { }
        }
    }
}
