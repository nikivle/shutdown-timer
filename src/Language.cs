using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

internal sealed class Language
{
    internal static readonly List<Language> All = Load();
    internal static Language Current = All[0];
    internal readonly string Code;
    private readonly Dictionary<string, string> labels = new Dictionary<string, string>();
    internal const string Preferences = @"HKEY_CURRENT_USER\Software\ShutdownTimer\Preferences";

    private Language(string code) { Code = code; }

    public override string ToString() { return labels["Name"]; }

    internal static string Get(string key) { return Current.labels[key]; }
    internal static bool Rtl { get { return Current.Code == "ar" || Current.Code == "ur"; } }

    private static List<Language> Load()
    {
        var result = new List<Language>();
        using (var reader = new StreamReader(typeof(Language).Assembly.GetManifestResourceStream("languages.txt")))
        {
            string line;
            Language lang = null;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                if (line.StartsWith("["))
                {
                    lang = new Language(line.Trim('[', ']'));
                    result.Add(lang);
                    continue;
                }
                int split = line.IndexOf('=');
                lang.labels.Add(line.Substring(0, split), line.Substring(split + 1));
            }
        }
        return result;
    }

    internal static void Initialize()
    {
        string code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        try { code = Registry.GetValue(Preferences, "Language", code) as string ?? code; }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
        Current = All.Find(item => item.Code == code) ?? All[0];
    }

    internal static void Save()
    {
        Registry.SetValue(Preferences, "Language", Current.Code, RegistryValueKind.String);
    }
}
