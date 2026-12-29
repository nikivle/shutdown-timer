using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class PreferencesWindow : ScaledWindow
{
    private readonly Label warning = new Label();
    private readonly Label quick = new Label();
    private readonly ComboBox lead = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown[] intervals = new NumericUpDown[4];
    private readonly Button save = new Button(), reset = new Button(), check = new Button();
    private readonly LinkLabel result = new LinkLabel { TextAlign = ContentAlignment.MiddleCenter };
    private readonly Action<Preferences> apply;
    private readonly Func<Version> fetch;
    private bool checking;
    private string updateMessage;
    private Version available;

    internal PreferencesWindow(Preferences current, Action<Preferences> onSave, Func<Version> latest)
        : base(420, 350)
    {
        apply = onSave;
        fetch = latest;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Controls.AddRange(new Control[] { warning, lead, quick, check, result, reset, save });
        foreach (var b in new[] { save, reset, check }) b.FlatStyle = FlatStyle.Flat;
        foreach (var label in new[] { warning, quick }) label.TextAlign = ContentAlignment.MiddleLeft;
        for (int i = 0; i < intervals.Length; i++)
        {
            var field = new NumericUpDown { Minimum = 1, Maximum = 1440, TextAlign = HorizontalAlignment.Center };
            intervals[i] = field;
            Controls.Add(field);
        }
        save.Click += delegate {
            try
            {
                var values = Array.ConvertAll(intervals, x => (int)x.Value);
                apply(new Preferences(Preferences.Leads[lead.SelectedIndex], values));
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Language.Get("Error")); }
        };
        AcceptButton = save;
        reset.Click += delegate { Populate(new Preferences()); };
        check.Click += delegate { CheckVersion(); };
        result.LinkClicked += delegate {
            try { using (Process.Start(new ProcessStartInfo(Updates.Latest) { UseShellExecute = true })) { } }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Language.Get("Error")); }
        };
        Localize();
        Populate(current);
    }

    internal void ApplyColors(Color paper, Color ink, Color primary, Color border, Color accent)
    {
        BackColor = paper;
        ForeColor = ink;
        foreach (Control c in Controls) { c.BackColor = paper; c.ForeColor = ink; }
        foreach (var b in new[] { reset, check, save }) b.FlatAppearance.BorderColor = border;
        save.BackColor = primary;
        save.ForeColor = Color.White;
        save.FlatAppearance.BorderSize = 0;
        result.LinkColor = result.VisitedLinkColor = result.ActiveLinkColor = accent;
    }

    private void Populate(Preferences prefs)
    {
        lead.SelectedIndex = Array.IndexOf(Preferences.Leads, prefs.Lead);
        for (int i = 0; i < intervals.Length; i++) intervals[i].Value = prefs.Presets[i];
    }

    internal void Localize()
    {
        RightToLeft = Language.Rtl ? RightToLeft.Yes : RightToLeft.No;
        Text = Language.Get("Settings");
        warning.Text = lead.AccessibleName = Language.Get("Lead");
        quick.Text = Language.Get("Presets");
        for (int i = 0; i < intervals.Length; i++) intervals[i].AccessibleName = quick.Text + " " + (i + 1);
        int selected = lead.SelectedIndex;
        lead.Items.Clear();
        foreach (int seconds in Preferences.Leads) lead.Items.Add(Preferences.WarningTime(seconds));
        lead.SelectedIndex = Math.Max(0, selected);
        reset.Text = Language.Get("Reset");
        save.Text = Language.Get("Save");
        ShowResult();
    }

    private void ShowResult()
    {
        check.Text = checking ? "…" : Language.Get("Check");
        check.Enabled = !checking;
        result.Text = updateMessage == null ? "GitHub  ·  v" + Updates.Current :
            Language.Get(updateMessage) + (available == null ? "" : "  ·  v" + available);
        result.LinkArea = new LinkArea(0, available == null ? 0 : result.Text.Length);
    }

    internal async void CheckVersion()
    {
        if (checking) return;
        checking = true;
        updateMessage = null;
        available = null;
        ShowResult();
        try
        {
            var latest = await Task.Run(fetch);
            if (latest > Updates.Current) { available = latest; updateMessage = "New"; }
            else updateMessage = "Current";
        }
        catch (Exception) { updateMessage = "Offline"; }
        checking = false;
        if (!IsDisposed) ShowResult();
    }

    protected override void LayoutContent(int scale)
    {
        Place(warning, 22, 17, 376, 26);
        Place(lead, 24, 47, 372, 32);
        Place(quick, 22, 88, 376, 30);
        for (int i = 0; i < intervals.Length; i++) Place(intervals[i], 24 + 95 * i, 123, 87, 32);
        Place(check, 24, 179, 372, 37);
        Place(result, 20, 219, 380, 54);
        Place(reset, 24, 285, 178, 40);
        Place(save, 218, 285, 178, 40);
    }
}
