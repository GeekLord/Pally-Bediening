// =====================================================================
//  Pally Bediening - de basis
//  Gemaakt door Jaap Wortel
//
//  [B01] Taal: Nederlands of Engels (T("nl", "en"))
//  [B02] Mappen: waar de instellingen, het gesprek en het logboek staan
//  [B03] Instellingen: instellingen.txt (sleutel=waarde)
//  [B04] Logboek: alles wat Pally op de computer deed, en de fouten
//  [B05] Schermlezer: iets laten voorlezen door JAWS, NVDA of Verteller
// =====================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PallyBediening
{
    // [B01] Alle teksten staan in de code in twee talen: T("Nederlands", "English").
    static class Taal
    {
        public static bool Engels;

        public static string T(string nl, string en) { return Engels ? en : nl; }

        public static string Code { get { return Engels ? "en" : "nl"; } }

        // De eerste keer: de taal van Windows (Nederlands en Fries = Nederlands, anders Engels).
        public static void Kies()
        {
            string t = Instellingen.Lees("taal", "");
            // Het installatieprogramma zet de gekozen taal in taal.txt naast het programma.
            try
            {
                string bestand = Path.Combine(Mappen.Programma, "taal.txt");
                if (File.Exists(bestand))
                {
                    string uitInstallatie = File.ReadAllText(bestand).Trim().ToLowerInvariant();
                    if (uitInstallatie == "nl" || uitInstallatie == "en") { t = uitInstallatie; Instellingen.Zet("taal", t); }
                    try { File.Delete(bestand); } catch { }
                }
            }
            catch { }
            if (t != "nl" && t != "en")
            {
                string w = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                t = (w == "nl" || w == "fy") ? "nl" : "en";
            }
            Engels = t == "en";
        }
    }

    // [B02] De mappen
    static class Mappen
    {
        public static string Programma { get { return AppDomain.CurrentDomain.BaseDirectory; } }

        // %APPDATA%\Pally Bediening: instellingen, gesprek, logboek en de sleutel van Pally
        public static string Eigen
        {
            get
            {
                string m = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pally Bediening");
                Directory.CreateDirectory(m);
                return m;
            }
        }
    }

    // [B03] Instellingen in een gewoon tekstbestand, regel voor regel: sleutel=waarde
    static class Instellingen
    {
        static readonly object Slot = new object();
        static Dictionary<string, string> waarden;

        static string Pad { get { return Path.Combine(Mappen.Eigen, "instellingen.txt"); } }

        static void Laad()
        {
            if (waarden != null) return;
            waarden = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(Pad))
                    foreach (string regel in File.ReadAllLines(Pad, Encoding.UTF8))
                    {
                        int i = regel.IndexOf('=');
                        if (i > 0) waarden[regel.Substring(0, i).Trim()] = regel.Substring(i + 1).Trim();
                    }
            }
            catch { }
        }

        public static string Lees(string sleutel, string standaard)
        {
            lock (Slot)
            {
                Laad();
                string w;
                return waarden.TryGetValue(sleutel, out w) ? w : standaard;
            }
        }

        public static bool Aan(string sleutel, bool standaard)
        {
            string w = Lees(sleutel, standaard ? "aan" : "uit");
            return w == "aan" || w == "ja" || w == "1" || w == "true";
        }

        public static int Getal(string sleutel, int standaard)
        {
            int g;
            return int.TryParse(Lees(sleutel, ""), out g) ? g : standaard;
        }

        public static void Zet(string sleutel, string waarde)
        {
            lock (Slot)
            {
                Laad();
                waarden[sleutel] = waarde;
                try
                {
                    var sb = new StringBuilder();
                    foreach (var kv in waarden) sb.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
                    // Veilig schrijven: eerst een nieuw bestand, dan pas vervangen.
                    string nieuw = Pad + ".nieuw";
                    File.WriteAllText(nieuw, sb.ToString(), new UTF8Encoding(true));
                    if (File.Exists(Pad)) File.Replace(nieuw, Pad, Pad + ".vorige");
                    else File.Move(nieuw, Pad);
                }
                catch (Exception ex) { Logboek.Fout("Instellingen bewaren", ex); }
            }
        }

        public static void Zet(string sleutel, bool aan) { Zet(sleutel, aan ? "aan" : "uit"); }
    }

    // [B04] Het logboek: %APPDATA%\Pally Bediening\logboek.txt
    // Hier staat alles wat Pally op de computer deed (en of jij het goedvond), en elke fout.
    // Wordt het bestand groter dan 2 MB, dan wordt het oude logboek logboek-vorige.txt.
    static class Logboek
    {
        static readonly object Slot = new object();

        public static string Pad { get { return Path.Combine(Mappen.Eigen, "logboek.txt"); } }

        public static void Schrijf(string tekst)
        {
            lock (Slot)
            {
                try
                {
                    var fi = new FileInfo(Pad);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        string oud = Path.Combine(Mappen.Eigen, "logboek-vorige.txt");
                        if (File.Exists(oud)) File.Delete(oud);
                        File.Move(Pad, oud);
                    }
                    File.AppendAllText(Pad, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + tekst.Replace("\r\n", "\n").Replace("\n", "\r\n    ") + "\r\n", new UTF8Encoding(true));
                }
                catch { }
            }
        }

        public static void Fout(string waar, Exception ex) { Schrijf("FOUT bij " + waar + ": " + ex); }
    }

    // [B05] Laat de schermlezer een tekst voorlezen, ook als de focus ergens anders staat.
    // JAWS via zijn eigen koppeling (FreedomSci.JawsApi), NVDA en Verteller via UI Automation (melding).
    // Zelfde manier als in R-Wave Studio en Jaaps Audio Editor.
    static class Schermlezer
    {
        static object jaws;
        static volatile bool jawsDraait;
        static System.Threading.Timer jawsKijker;
        static MethodInfo melding;
        static object soortMelding, alles;
        static bool meldingGezocht;

        public static bool Meld(Control waar, string tekst)
        {
            if (string.IsNullOrEmpty(tekst) || waar == null) return false;
            object j = Jaws();
            if (j != null)
            {
                try { j.GetType().InvokeMember("SayString", BindingFlags.InvokeMethod, null, j, new object[] { tekst, false }); return true; }
                catch { jaws = null; }
            }
            try
            {
                if (!meldingGezocht)
                {
                    meldingGezocht = true;
                    Assembly wf = typeof(Form).Assembly;
                    Type soort = wf.GetType("System.Windows.Forms.Automation.AutomationNotificationKind");
                    Type verwerking = wf.GetType("System.Windows.Forms.Automation.AutomationNotificationProcessing");
                    if (soort != null && verwerking != null)
                    {
                        melding = typeof(AccessibleObject).GetMethod("RaiseAutomationNotification", new Type[] { soort, verwerking, typeof(string) });
                        soortMelding = Enum.ToObject(soort, 2);   // ActionCompleted
                        alles = Enum.ToObject(verwerking, 0);     // alles voorlezen
                    }
                }
                if (melding == null) return false;
                object uitkomst = melding.Invoke(waar.AccessibilityObject, new object[] { soortMelding, alles, tekst });
                return uitkomst is bool ? (bool)uitkomst : true;
            }
            catch { return false; }
        }

        // Draait JAWS? Dat zoeken gebeurt elke 20 seconden op de achtergrond.
        static object Jaws()
        {
            if (jawsKijker == null)
                jawsKijker = new System.Threading.Timer(delegate
                {
                    try
                    {
                        Process[] p = Process.GetProcessesByName("jfw");
                        jawsDraait = p.Length > 0;
                        foreach (Process x in p) x.Dispose();
                    }
                    catch { jawsDraait = false; }
                }, null, 0, 20000);
            if (!jawsDraait) { jaws = null; return null; }
            if (jaws == null)
            {
                try
                {
                    Type t = Type.GetTypeFromProgID("FreedomSci.JawsApi");
                    if (t != null) jaws = Activator.CreateInstance(t);
                }
                catch { jaws = null; jawsDraait = false; }
            }
            return jaws;
        }
    }
}
