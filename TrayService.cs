namespace VolumeMixer;

internal sealed class TrayService : IDisposable
{
    readonly System.Windows.Forms.NotifyIcon _icon;
    readonly Func<List<Profile>> _profiles;
    readonly Action<Profile> _apply;
    readonly Action _open, _exit;

    public TrayService(Func<List<Profile>> profiles, Action<Profile> apply, Action open, Action exit)
    {
        _profiles = profiles; _apply = apply; _open = open; _exit = exit;

        _icon = new System.Windows.Forms.NotifyIcon { Text = "Mixér hlasitosti", Visible = false };
        try
        {
            _icon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)
                         ?? System.Drawing.SystemIcons.Application;
        }
        catch { _icon.Icon = System.Drawing.SystemIcons.Application; }

        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left) _open();
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Opening += (_, _) => Rebuild(menu);
        _icon.ContextMenuStrip = menu;
    }

    public bool Visible
    {
        get => _icon.Visible;
        set => _icon.Visible = value;
    }

    public void Notify(string text)
    {
        if (!_icon.Visible) return;
        _icon.ShowBalloonTip(1500, "Mixér hlasitosti", text, System.Windows.Forms.ToolTipIcon.Info);
    }

    void Rebuild(System.Windows.Forms.ContextMenuStrip m)
    {
        m.Items.Clear();
        m.Items.Add("Otevřít mixér", null, (_, _) => _open());

        var profiles = _profiles();
        if (profiles.Count > 0)
        {
            m.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            foreach (var p in profiles)
            {
                var prof = p;
                m.Items.Add("Profil: " + prof.Name, null, (_, _) => _apply(prof));
            }
        }

        m.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        m.Items.Add("Ukončit", null, (_, _) => _exit());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
