// =====================================================================
//  Pally Bediening - het uiterlijk (Jaaps wens, 7 dec 2026: mooi voor zienden, goed voor slechtzienden,
//  en voor de schermlezer verandert er niets)
//  Gemaakt door Jaap Wortel
//
//  [U01] Thema's: Licht, Donker, Geel op zwart (hoog contrast) en Windows (volgt hoog contrast van Windows).
//  [U02] Letters: Ctrl+plus, Ctrl+min en Ctrl+0; tussen 10 en 32 punten (instelling "letter").
//  [U03] Het gesprek als ballonnetjes: een zelf getekende lijst. Elk bericht is één regel in de lijst
//        ("Pally: ..."), dus de schermlezer leest bericht voor bericht met de pijltjes.
//        Enter opent het bericht in een eigen venster (om te lezen en te kopiëren), Ctrl+C kopieert het.
//  [U04] De kop: naam, en of Pally gekoppeld is en WhatsApp aan staat (alleen om te zien; staat ook in de menu's).
//  Effen kleuren, geen kleurverloop of glimmende pilletjes: Jaap wil niet dat het eruitziet alsof het met AI is gemaakt.
// =====================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;
using static PallyBediening.Taal;

namespace PallyBediening
{
    // [U01]
    class Thema
    {
        public string Naam;
        public Color Achter, Kaart, Tekst, Zacht, Rand, Accent, OpAccent, Focus, Jij, OpJij, PallyKleur, OpPally, ComputerKleur, OpComputer, WhatsAppKleur, OpWhatsApp, Goed, Uit;
        public bool Systeem;   // de kleuren van Windows (hoog contrast)

        public static Thema Huidig = Licht();

        // Licht: papierwit met donkergroen, geen kleurverloop (Jaaps wens: niet het uiterlijk van een AI-programma)
        public static Thema Licht()
        {
            return new Thema
            {
                Naam = "licht", Achter = Color.FromArgb(244, 241, 234), Kaart = Color.White, Tekst = Color.FromArgb(31, 35, 40), Zacht = Color.FromArgb(87, 83, 78),
                Rand = Color.FromArgb(196, 189, 176), Accent = Color.FromArgb(30, 94, 78), OpAccent = Color.White, Focus = Color.FromArgb(194, 65, 12),
                Jij = Color.FromArgb(30, 94, 78), OpJij = Color.White, PallyKleur = Color.White, OpPally = Color.FromArgb(31, 35, 40),
                ComputerKleur = Color.FromArgb(236, 232, 223), OpComputer = Color.FromArgb(55, 52, 48), WhatsAppKleur = Color.FromArgb(220, 240, 214), OpWhatsApp = Color.FromArgb(31, 35, 40),
                Goed = Color.FromArgb(21, 128, 61), Uit = Color.FromArgb(150, 143, 133)
            };
        }

        public static Thema Donker()
        {
            return new Thema
            {
                Naam = "donker", Achter = Color.FromArgb(28, 28, 30), Kaart = Color.FromArgb(40, 40, 43), Tekst = Color.FromArgb(236, 233, 226), Zacht = Color.FromArgb(190, 185, 176),
                Rand = Color.FromArgb(88, 86, 82), Accent = Color.FromArgb(94, 180, 156), OpAccent = Color.FromArgb(20, 20, 22), Focus = Color.FromArgb(251, 146, 60),
                Jij = Color.FromArgb(38, 112, 94), OpJij = Color.White, PallyKleur = Color.FromArgb(52, 52, 56), OpPally = Color.FromArgb(236, 233, 226),
                ComputerKleur = Color.FromArgb(40, 40, 43), OpComputer = Color.FromArgb(190, 185, 176), WhatsAppKleur = Color.FromArgb(32, 74, 56), OpWhatsApp = Color.White,
                Goed = Color.FromArgb(110, 200, 140), Uit = Color.FromArgb(120, 117, 112)
            };
        }

        // Voor slechtzienden: geel op zwart, alles met dikke randen.
        public static Thema Geel()
        {
            return new Thema
            {
                Naam = "geel", Achter = Color.Black, Kaart = Color.Black, Tekst = Color.Yellow, Zacht = Color.Yellow, Rand = Color.Yellow,
                Accent = Color.Yellow, OpAccent = Color.Black, Focus = Color.White, Jij = Color.Yellow, OpJij = Color.Black, PallyKleur = Color.Black, OpPally = Color.Yellow,
                ComputerKleur = Color.Black, OpComputer = Color.White, WhatsAppKleur = Color.Black, OpWhatsApp = Color.Cyan, Goed = Color.Lime, Uit = Color.White
            };
        }

        public static Thema VanWindows()
        {
            return new Thema
            {
                Naam = "windows", Systeem = true, Achter = SystemColors.Window, Kaart = SystemColors.Window, Tekst = SystemColors.WindowText, Zacht = SystemColors.WindowText,
                Rand = SystemColors.WindowText, Accent = SystemColors.Highlight, OpAccent = SystemColors.HighlightText, Focus = SystemColors.Highlight,
                Jij = SystemColors.Highlight, OpJij = SystemColors.HighlightText, PallyKleur = SystemColors.Window, OpPally = SystemColors.WindowText,
                ComputerKleur = SystemColors.Window, OpComputer = SystemColors.WindowText, WhatsAppKleur = SystemColors.Window, OpWhatsApp = SystemColors.WindowText,
                Goed = SystemColors.WindowText, Uit = SystemColors.GrayText
            };
        }

        public bool Contrast { get { return Naam == "geel" || Systeem; } }

        // Het thema uit de instellingen. Staat hoog contrast van Windows aan, dan altijd de kleuren van Windows.
        public static void Kies()
        {
            if (SystemInformation.HighContrast) { Huidig = VanWindows(); return; }
            switch (Instellingen.Lees("thema", "licht"))
            {
                case "donker": Huidig = Donker(); break;
                case "geel": Huidig = Geel(); break;
                case "windows": Huidig = VanWindows(); break;
                default: Huidig = Licht(); break;
            }
        }

        // [U02] De lettergrootte
        public static float Letter { get { return Math.Max(10, Math.Min(32, Instellingen.Getal("letter", 12))); } }

        // De kleuren op alle onderdelen. Namen, sneltoetsen en Tab-volgorde blijven precies hetzelfde.
        public void Pas(Control c)
        {
            var t = this;
            if (c is Form || c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel || c is Label) { c.BackColor = c is Label ? Color.Transparent : t.Achter; c.ForeColor = t.Tekst; }
            if (c is Label && ((Label)c).Tag as string == "zacht") c.ForeColor = t.Zacht;
            if (c is TextBox || c is ListBox || c is ComboBox) { c.BackColor = t.Kaart; c.ForeColor = t.Tekst; }
            if (c is CheckBox || c is RadioButton) { c.ForeColor = t.Tekst; c.BackColor = t.Achter; }
            var b = c as Button;
            if (b != null)
            {
                bool hoofd = b.Tag as string == "hoofd";
                if (t.Systeem) { b.FlatStyle = FlatStyle.Standard; b.UseVisualStyleBackColor = true; }
                else
                {
                    b.FlatStyle = FlatStyle.Flat;
                    b.BackColor = hoofd ? t.Accent : t.Kaart;
                    b.ForeColor = hoofd ? t.OpAccent : t.Tekst;
                    b.FlatAppearance.BorderColor = hoofd ? t.Accent : t.Rand;
                    b.FlatAppearance.BorderSize = t.Contrast ? 2 : 1;
                    b.FlatAppearance.MouseOverBackColor = hoofd ? Mix(t.Accent, t.Tekst, 0.15f) : Mix(t.Kaart, t.Accent, 0.12f);
                    b.Cursor = Cursors.Hand;
                    if (!(b.Tag is Thema))
                    {
                        // Een dikke, opvallende rand om de knop met de focus (één keer aanmelden)
                        b.Enter += delegate { if (!Huidig.Systeem) { b.FlatAppearance.BorderSize = 4; b.FlatAppearance.BorderColor = Huidig.Focus; } };
                        b.Leave += delegate { if (!Huidig.Systeem) { b.FlatAppearance.BorderSize = Huidig.Contrast ? 2 : 1; b.FlatAppearance.BorderColor = b.Tag as string == "hoofd" || (b.Tag as Thema) != null ? Huidig.Accent : Huidig.Rand; } };
                    }
                }
            }
            foreach (Control k in c.Controls) Pas(k);
        }

        public static Color Mix(Color a, Color b, float f)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * f), (int)(a.G + (b.G - a.G) * f), (int)(a.B + (b.B - a.B) * f));
        }

        public static GraphicsPath Rond(Rectangle r, int straal)
        {
            var p = new GraphicsPath();
            int d = straal * 2;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // [U03] Het gesprek als ballonnetjes
    class Bericht
    {
        public string Wie, Tekst, Soort;   // Soort: jij, pally, computer, whatsapp
        public DateTime Tijd = DateTime.Now;
        public Bericht Heel;               // bij een lang bericht dat in stukken is geknipt: het hele bericht
        public override string ToString() { return Wie + ": " + Tekst; }   // dit leest de schermlezer
    }

    class GesprekLijst : ListBox
    {
        const int Marge = 8, Binnen = 10, MaxHoogte = 255;   // Windows kan een lijstregel niet hoger maken dan 255
        readonly List<Bericht> berichten = new List<Bericht>();

        public GesprekLijst()
        {
            DrawMode = DrawMode.OwnerDrawVariable;
            IntegralHeight = false;
            BorderStyle = BorderStyle.FixedSingle;
            HorizontalScrollbar = false;
        }

        public void Voeg(string wie, string tekst, string soort)
        {
            var b = new Bericht { Wie = wie, Tekst = tekst.Replace("\r\n", "\n").Replace("\n", "\r\n").Trim(), Soort = soort };
            berichten.Add(b);
            int eerste = Items.Count;
            foreach (Bericht deel in Knip(b)) Items.Add(deel);
            // Staat de focus niet in de lijst: naar het nieuwe bericht, zodat je daar begint als je in de lijst komt.
            if (!Focused) SelectedIndex = eerste;
            TopIndex = Math.Max(0, Items.Count - 1);
        }

        public void Wis() { berichten.Clear(); Items.Clear(); }

        public string AlsTekst()
        {
            var sb = new StringBuilder();
            foreach (Bericht b in berichten) sb.Append(b.Tijd.ToString("HH:mm")).Append("  ").Append(b.Wie).Append(": ").Append(b.Tekst).Append("\r\n\r\n");
            return sb.ToString();
        }

        // Het hele bericht bij de gekozen regel (ook als die een vervolg is)
        public Bericht Gekozen { get { var d = SelectedItem as Bericht; return d == null ? null : (d.Heel ?? d); } }

        int Breedte { get { return Math.Max(220, (int)((ClientSize.Width - 2 * Marge) * 0.8)); } }

        Font Vet { get { return new Font(Font, FontStyle.Bold); } }

        // Een bericht in stukken die in een lijstregel passen (eerst op alinea's, dan op woorden)
        List<Bericht> Knip(Bericht b)
        {
            var uit = new List<Bericht>();
            int tekstBreed = Breedte - 2 * Binnen;
            int kop;
            using (Font v = Vet) kop = TextRenderer.MeasureText(b.Wie, v).Height;
            int ruimte = MaxHoogte - kop - 2 * Binnen - Marge - 2;
            var woorden = new List<string>(System.Text.RegularExpressions.Regex.Split(b.Tekst, @"(?<=\s)"));
            var stuk = new StringBuilder();
            Func<string, int> hoogte = s => TextRenderer.MeasureText(s.Length == 0 ? " " : s, Font, new Size(tekstBreed, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
            foreach (string w in woorden)
            {
                if (stuk.Length > 0 && hoogte(stuk + w) > ruimte)
                {
                    uit.Add(new Bericht { Wie = uit.Count == 0 ? b.Wie : b.Wie + T(" (verder)", " (continued)"), Tekst = stuk.ToString().Trim(), Soort = b.Soort, Tijd = b.Tijd, Heel = b });
                    stuk.Clear();
                }
                stuk.Append(w);
            }
            uit.Add(new Bericht { Wie = uit.Count == 0 ? b.Wie : b.Wie + T(" (verder)", " (continued)"), Tekst = stuk.ToString().Trim(), Soort = b.Soort, Tijd = b.Tijd, Heel = b });
            return uit;
        }

        // Na een andere breedte of lettergrootte: alles opnieuw knippen en meten.
        public void Vernieuw()
        {
            Bericht gekozen = Gekozen;
            BeginUpdate();
            Items.Clear();
            int kies = -1;
            foreach (Bericht b in berichten)
            {
                if (b == gekozen) kies = Items.Count;
                foreach (Bericht d in Knip(b)) Items.Add(d);
            }
            if (kies >= 0) SelectedIndex = kies;
            TopIndex = Math.Max(0, kies >= 0 ? kies : Items.Count - 1);
            EndUpdate();
        }

        int vorigeBreedte;
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Math.Abs(ClientSize.Width - vorigeBreedte) > 30 && berichten.Count > 0) { vorigeBreedte = ClientSize.Width; Vernieuw(); }
        }

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var b = (Bericht)Items[e.Index];
            int tekst = TextRenderer.MeasureText(e.Graphics, b.Tekst.Length == 0 ? " " : b.Tekst, Font, new Size(Breedte - 2 * Binnen, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
            int kop;
            using (Font v = Vet) kop = TextRenderer.MeasureText(e.Graphics, b.Wie, v).Height;
            e.ItemHeight = Math.Min(MaxHoogte, tekst + kop + 2 * Binnen + Marge + 2);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            Thema t = Thema.Huidig;
            using (var achter = new SolidBrush(t.Kaart)) e.Graphics.FillRectangle(achter, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var b = (Bericht)Items[e.Index];
            Color kleur, op;
            bool rechts = false;
            switch (b.Soort)
            {
                case "jij": kleur = t.Jij; op = t.OpJij; rechts = true; break;
                case "whatsapp": kleur = t.WhatsAppKleur; op = t.OpWhatsApp; rechts = true; break;
                case "computer": kleur = t.ComputerKleur; op = t.OpComputer; break;
                default: kleur = t.PallyKleur; op = t.OpPally; break;
            }
            int breed = Math.Min(Breedte, e.Bounds.Width - 2 * Marge);
            var r = new Rectangle(rechts ? e.Bounds.Right - Marge - breed : e.Bounds.X + Marge, e.Bounds.Y + Marge / 2, breed, e.Bounds.Height - Marge);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath pad = Thema.Rond(r, 6))
            {
                using (var vul = new SolidBrush(kleur)) e.Graphics.FillPath(vul, pad);
                bool gekozen = (e.State & DrawItemState.Selected) != 0;
                using (var rand = new Pen(gekozen ? t.Focus : t.Rand, gekozen ? 4 : (t.Contrast ? 2 : 1))) e.Graphics.DrawPath(rand, pad);
            }
            int y = r.Y + Binnen;
            using (Font v = Vet)
            {
                string kop = b.Wie + "    " + b.Tijd.ToString("HH:mm");
                TextRenderer.DrawText(e.Graphics, kop, v, new Point(r.X + Binnen, y), op, TextFormatFlags.NoPrefix);
                y += TextRenderer.MeasureText(e.Graphics, kop, v).Height;
            }
            TextRenderer.DrawText(e.Graphics, b.Tekst, Font, new Rectangle(r.X + Binnen, y, r.Width - 2 * Binnen, r.Bottom - y), op,
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
        }
    }

    // [U04] De kop bovenaan (niet focusbaar, alleen om te zien)
    class Kop : Control
    {
        public bool Gekoppeld, WhatsApp, Bezig;
        public string Extra = "";

        public Kop()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            TabStop = false;
            AccessibleRole = AccessibleRole.None;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Thema t = Thema.Huidig;
            var g = e.Graphics;
            using (var b = new SolidBrush(t.Kaart)) g.FillRectangle(b, ClientRectangle);
            using (var b = new SolidBrush(t.Accent)) g.FillRectangle(b, 0, Height - 4, Width, 4);
            int x = 22;
            using (var f = new Font("Segoe UI Semibold", Math.Max(14f, Font.Size * 1.45f)))
            {
                TextRenderer.DrawText(g, "Pally Bediening", f, new Point(x, 10), t.Tekst, TextFormatFlags.NoPrefix);
                int h = TextRenderer.MeasureText("Pally Bediening", f).Height;
                TextRenderer.DrawText(g, T("Je computer besturen met Pally, ook vanuit WhatsApp", "Control your computer with Pally, also from WhatsApp"), Font, new Point(x + 1, 8 + h), t.Zacht, TextFormatFlags.NoPrefix);
            }
            // Rechts: twee regels met een vierkantje (groen = aan)
            string r1 = Bezig ? T("Pally is bezig", "Pally is working") : Gekoppeld ? T("Pally: gekoppeld", "Pally: linked") : T("Pally: niet gekoppeld", "Pally: not linked");
            string r2 = WhatsApp ? T("WhatsApp: aan", "WhatsApp: on") : T("WhatsApp: uit", "WhatsApp: off");
            int hoog = TextRenderer.MeasureText("Ag", Font).Height;
            int breed = Math.Max(TextRenderer.MeasureText(r1, Font).Width, TextRenderer.MeasureText(r2, Font).Width) + 26;
            int rx = Width - 22 - breed, y = (Height - 4 - 2 * hoog - 4) / 2;
            Regel(g, rx, y, r1, Gekoppeld || Bezig, t);
            Regel(g, rx, y + hoog + 4, r2, WhatsApp, t);
        }

        void Regel(Graphics g, int x, int y, string tekst, bool aan, Thema t)
        {
            int hoog = TextRenderer.MeasureText("Ag", Font).Height, d = Math.Max(8, hoog / 2);
            var vak = new Rectangle(x, y + (hoog - d) / 2, d, d);
            using (var b = new SolidBrush(aan ? t.Goed : t.Kaart)) g.FillRectangle(b, vak);
            using (var p = new Pen(aan ? t.Goed : t.Uit, t.Contrast ? 2 : 1)) g.DrawRectangle(p, vak);
            TextRenderer.DrawText(g, tekst, Font, new Point(x + d + 10, y), t.Tekst, TextFormatFlags.NoPrefix);
        }
    }
}
