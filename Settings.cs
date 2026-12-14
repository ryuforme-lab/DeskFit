using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Ui
{
    // Matches the settings picker and the Language DWORD: 0 Auto, 1 Japanese, 2 English.
    internal static int Language;
    internal static string T(string ja,string en)
    {
        bool japanese = Language == 1 || (Language == 0 &&
            System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja");
        return japanese ? ja : en;
    }
}

internal sealed class Preferences
{
    internal bool Auto = true, Wheel = true, Swap = true, Preview = true, Tabs = true;
    internal bool Linked = true, Fill, Tips = true;
    internal int Gap;
    internal bool HoldMenu = true, MapButton = true, ButtonLeft;
    internal int ButtonOpacity = 85;
    internal int Fit = 17, Exchange = 18, Skip = 16, UndoKey = 'Z';
    internal int Language;
    const string Config = @"Software\DeskFit";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

    internal static Preferences Load()
    {
        var p = new Preferences();
        using (var key = Registry.CurrentUser.OpenSubKey(Config))
        {
            if (key == null) return p;
            var lang = key.GetValue("Language");
            if (lang is int && (int)lang >= 0 && (int)lang <= 2) p.Language = (int)lang;
            var hint = key.GetValue("ResizeHint");
            if (hint is int) p.Tips = (int)hint != 0;
            var flags = key.GetValue("Options") as byte[];
            if (flags == null || (flags.Length != 9 && flags.Length != 12 && flags.Length != 16)) return p;
            if (flags.Length == 16)
            {
                p.HoldMenu = flags[12]!=0;
                p.MapButton = flags[13]!=0;
                p.ButtonLeft = flags[14]!=0;
                p.ButtonOpacity = Math.Max(30,Math.Min(100,(int)flags[15]));
            }
            if (flags.Length >= 12)
            {
                p.Linked = flags[9]!=0;
                p.Fill = flags[10]!=0;
                p.Gap = Math.Min(30,(int)flags[11]);
            }
            p.Auto = flags[0]!=0; p.Wheel = flags[1]!=0; p.Swap = flags[2]!=0;
            p.Preview = flags[3]!=0; p.Tabs = flags[4]!=0;
            var keys = new[] { flags[5], flags[6], flags[7] };
            Array.Sort(keys);
            if (keys[0]==16 && keys[1]==17 && keys[2]==18)
            {
                p.Fit = flags[5]; p.Exchange = flags[6]; p.Skip = flags[7];
            }
            if (flags[8]==0 || (flags[8]>='A' && flags[8]<='Z')) p.UndoKey = flags[8];
        }
        return p;
    }

    internal static bool Startup
    {
        get
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Run))
                return key != null && string.Equals(key.GetValue("DeskFit") as string, Command,
                    StringComparison.OrdinalIgnoreCase);
        }
    }

    internal void Save(bool startup)
    {
        if (startup != Startup)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Run))
            {
                if (startup) key.SetValue("DeskFit", Command, RegistryValueKind.String);
                else key.DeleteValue("DeskFit", false);
            }
        }
        using (var key = Registry.CurrentUser.CreateSubKey(Config))
        {
            key.SetValue("Language", Language, RegistryValueKind.DWord);
            key.SetValue("ResizeHint", Tips ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("Options", new byte[] { Convert.ToByte(Auto), Convert.ToByte(Wheel),
                Convert.ToByte(Swap), Convert.ToByte(Preview), Convert.ToByte(Tabs),
                (byte)Fit,(byte)Exchange,(byte)Skip,(byte)UndoKey,
                Convert.ToByte(Linked), Convert.ToByte(Fill), (byte)Gap,
                Convert.ToByte(HoldMenu), Convert.ToByte(MapButton), Convert.ToByte(ButtonLeft), (byte)ButtonOpacity });
        }
    }
}

internal sealed class UndoShortcut : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,int key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    readonly Action restore;
    internal bool Active { get; private set; }

    internal UndoShortcut(Action action)
    {
        restore = action;
        CreateHandle(new CreateParams { Parent = (IntPtr)(-3) });
    }

    internal void Set(int key)
    {
        if (Active) UnregisterHotKey(Handle,1);
        Active = key != 0 && RegisterHotKey(Handle,1,0x4003,key); // Ctrl + Alt, no repeat
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && m.WParam == (IntPtr)1) restore();
        else base.WndProc(ref m);
    }

    public void Dispose()
    {
        Set(0);
        DestroyHandle();
    }
}

internal sealed partial class DeskFit
{
    Preferences options = Preferences.Load();
    readonly UndoShortcut shortcut;
    SettingsForm settings;

    void ConfigureShortcut()
    {
        shortcut.Set(options.UndoKey);
        undoItem.ShortcutKeyDisplayString = shortcut.Active ? "Ctrl+Alt+"+(char)options.UndoKey : "";
    }

    void OpenSettings()
    {
        if (settings != null) { settings.Activate(); return; }
        settings = new SettingsForm(options,icon,delegate(Preferences next, bool startup) {
            next.Save(startup);
            options = next;
            HideMapTools();
            ApplyLanguage();
            ConfigureFill();
            ConfigureShortcut();
            if (options.UndoKey != 0 && !shortcut.Active)
                Notice(Ui.T("ショートカットが使用中です。トレイの「元に戻す」も使えます。","The shortcut is in use by another app. You can still use Undo in the tray menu."));
        });
        settings.FormClosed += delegate { settings = null; RefreshSoon(); };
        settings.Show();
    }
}

internal sealed class SettingsForm : Form
{
    readonly CheckBox auto, wheel, swap, preview, tabs, startup, linked, fill, tips;
    readonly NumericUpDown gap;
    readonly CheckBox holdMenu, mapButton;
    readonly ComboBox buttonSide;
    readonly NumericUpDown opacity;
    readonly ComboBox fit, exchange, skip, undo, language;
    readonly Action<Preferences,bool> save;
    readonly Color accent = Color.FromArgb(0,104,107);
    readonly Color ink = Color.FromArgb(19,48,68);
    static readonly string[] Mods = { "Shift", "Ctrl", "Alt" };

    internal SettingsForm(Preferences p, Icon icon, Action<Preferences,bool> apply)
    {
        save = apply;
        SuspendLayout();
        Text = Ui.T("DeskFit の設定","DeskFit Settings");
        Icon = icon;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        BackColor = Color.White;
        ForeColor = ink;
        Font = new Font("Yu Gothic UI",10F);
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(480,738);

        var top = new Panel { Bounds = new Rectangle(0,0,480,66), BackColor = ink };
        top.Controls.Add(new PictureBox { Image = icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom,
            Bounds = new Rectangle(24,17,32,32) });
        top.Controls.Add(new Label { Text="DeskFit", ForeColor=Color.White, AutoSize=true,
            Location=new Point(67,15), Font=new Font("Segoe UI",17F,FontStyle.Bold) });
        top.Controls.Add(new Label { Text="v1.5", ForeColor=Color.FromArgb(98,239,202),
            TextAlign=ContentAlignment.MiddleRight, Bounds=new Rectangle(361,15,92,36) });
        Controls.Add(top);

        Heading(Ui.T("配置の動作","Placement"),80);
        auto = Tick(Ui.T("モニターをまたいだら自動で配置する","Place automatically when dragged to another monitor"),111,p.Auto);
        tabs = Tick(Ui.T("ブラウザから切り離したタブも対象にする","Include tabs detached from browsers"),141,p.Tabs);
        preview = Tick(Ui.T("ドラッグ中に配置先を表示する","Show the destination while dragging"),171,p.Preview);
        wheel = Tick(Ui.T("ホイールで配置候補を切り替える","Cycle through placements with the mouse wheel"),201,p.Wheel);
        swap = Tick(Ui.T("別のウィンドウと位置・サイズを交換する","Swap position and size with another window"),231,p.Swap);

        Heading(Ui.T("隣り合うウィンドウ","Adjacent windows"),270);
        linked = Tick(Ui.T("境界をドラッグすると隣の窓もリサイズする","Resize both windows when dragging a shared edge"),300,p.Linked);
        fill = Tick(Ui.T("窓を閉じたときに隣の窓で隙間を埋める","Fill gaps with adjacent windows when a window closes"),330,p.Fill);
        tips = Tick(Ui.T("連動する境界で操作のヒントを表示する","Show a hint on edges that resize a neighbor"),360,p.Tips);
        Controls.Add(new Label { Text=Ui.T("ウィンドウ間の余白（0～30 px）","Gap between windows (0–30 px)"),
            Bounds=new Rectangle(24,395,295,27), TextAlign=ContentAlignment.MiddleLeft });
        gap = new NumericUpDown { Maximum=30, Value=p.Gap, TextAlign=HorizontalAlignment.Right,
            Bounds=new Rectangle(345,396,80,28) };
        Controls.Add(gap);
        Controls.Add(new Label { Text="px",Bounds=new Rectangle(429,395,34,27),TextAlign=ContentAlignment.MiddleLeft });
        Heading(Ui.T("キーの割り当て","Key assignments"),434);
        fit = Choice(Ui.T("空き領域に配置","Place in free space"),466,Mods,p.Fit-16);
        exchange = Choice(Ui.T("位置を交換","Swap positions"),501,Mods,p.Exchange-16);
        skip = Choice(Ui.T("配置をスキップ","Skip placement"),536,Mods,p.Skip-16);
        string[] keys = new string[27];
        keys[0]=Ui.T("オフ","Off");
        for (int i=1;i<=26;i++) keys[i]="Ctrl + Alt + "+(char)('A'+i-1);
        undo = Choice(Ui.T("元に戻す","Undo"),571,keys,p.UndoKey==0 ? 0 : p.UndoKey-'A'+1);
        startup = Tick(Ui.T("Windows へのサインイン時に DeskFit を起動する","Start DeskFit when I sign in to Windows"),617,Preferences.Startup);

        var general = new System.Collections.Generic.List<Control>();
        foreach(Control item in Controls) if(item!=top) general.Add(item);
        Heading(Ui.T("ミニマップの開き方","Opening the minimap"),86);
        holdMenu = Tick(Ui.T("タイトルバーの空白を右クリックで長押し（0.4秒）","Right-click and hold empty title bar space (0.4 s)"),122,p.HoldMenu);
        mapButton = Tick(Ui.T("タイトルバーにマウスを置いたときにボタンを表示","Show a button when hovering over the title bar"),158,p.MapButton);
        buttonSide = Choice(Ui.T("ボタンの表示位置","Button position"),207,new[]{Ui.T("右寄せ","Right"),Ui.T("左寄せ","Left")},p.ButtonLeft?1:0);
        Controls.Add(new Label { Text=Ui.T("ボタンの不透明度（%）","Button opacity (%)"), Bounds=new Rectangle(24,248,248,28) });
        opacity = new NumericUpDown { Minimum=30, Maximum=100, Increment=5, Value=p.ButtonOpacity,
            Bounds=new Rectangle(280,246,173,28) };
        Controls.Add(opacity);
        Heading(Ui.T("配置の操作","How to place windows"),318);
        Controls.Add(new Label { Text=Ui.T("空き領域をクリックすると、そこに窓が収まります。\nほかの窓をクリックすると位置と大きさを交換します。\n枠をドラッグして好きな範囲に置くこともできます。\n\n選択をやめるには、マップの外をクリックします。\n通常の右クリックでは元のメニューが開きます。","Click a free area to fit the window there.\nClick another window to swap position and size.\nOr drag to draw any area you like.\n\nClick outside the map to cancel.\nA normal right-click opens the original menu."),
            Bounds=new Rectangle(24,360,435,220) });
        var mapControls = new System.Collections.Generic.List<Control>();
        foreach(Control item in Controls)
            if(item!=top && !general.Contains(item)) {mapControls.Add(item); item.Visible=false;}
        var page = new Button { Text=Ui.T("ミニマップ設定","Minimap settings"), Bounds=new Rectangle(240,16,146,35),
            ForeColor=Color.White, FlatStyle=FlatStyle.Flat, BackColor=accent };
        page.FlatAppearance.BorderSize=0;
        top.Controls.Add(page);
        bool mapPage=false;
        page.Click+=delegate {
            mapPage=!mapPage;
            foreach(var item in general) item.Visible=!mapPage;
            foreach(var item in mapControls) item.Visible=mapPage;
            page.Text=mapPage ? Ui.T("基本設定に戻る","Back to general") : Ui.T("ミニマップ設定","Minimap settings");
        };
        var bottom = new Panel { Bounds=new Rectangle(0,662,480,76),BackColor=Color.FromArgb(241,246,248) };
        var cancel = new Button { Text=Ui.T("キャンセル","Cancel"),DialogResult=DialogResult.Cancel,
            Bounds=new Rectangle(229,19,108,38),BackColor=Color.White,FlatStyle=FlatStyle.Flat };
        cancel.FlatAppearance.BorderColor=Color.FromArgb(182,201,212);
        var ok = new Button { Text=Ui.T("保存","Save"),BackColor=accent,ForeColor=Color.White,
            Bounds=new Rectangle(348,19,106,38),FlatStyle=FlatStyle.Flat };
        ok.FlatAppearance.BorderSize=0;
        ok.Click += SaveClick;
        cancel.Click += delegate { Close(); };
        language = new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(24,29,194,27) };
        language.Items.AddRange(new[]{"Auto / 自動","日本語","English"});
        language.SelectedIndex=p.Language;
        bottom.Controls.AddRange(new Control[]{cancel,ok,
            new Label { Text="Language / 言語",Bounds=new Rectangle(24,7,194,20),TextAlign=ContentAlignment.MiddleLeft },language});
        Controls.Add(bottom);
        AcceptButton=ok;
        CancelButton=cancel;
        ResumeLayout(true);
    }

    void Heading(string text,int top)
    {
        Controls.Add(new Label { Text=text, ForeColor=accent, Font=new Font(Font,FontStyle.Bold),
            Bounds=new Rectangle(23,top,400,26),TextAlign=ContentAlignment.MiddleLeft });
    }

    CheckBox Tick(string text,int top,bool value)
    {
        var box=new CheckBox { Text=text, Checked=value,Bounds=new Rectangle(27,top,432,27) };
        Controls.Add(box);
        return box;
    }

    ComboBox Choice(string label,int top,string[] values,int selected)
    {
        Controls.Add(new Label { Text=label,Bounds=new Rectangle(24,top,246,26),
            TextAlign=ContentAlignment.MiddleLeft });
        var box=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(280,top,173,27) };
        box.Items.AddRange(values);
        box.SelectedIndex=selected;
        Controls.Add(box);
        return box;
    }

    void SaveClick(object sender,EventArgs e)
    {
        int a=fit.SelectedIndex, b=exchange.SelectedIndex, c=skip.SelectedIndex;
        if (a==b || b==c || a==c)
        {
            MessageBox.Show(this,Ui.T("配置・交換・スキップには別々のキーを選んでください。","Choose different keys for Place, Swap, and Skip."),Text);
            return;
        }
        try
        {
            save(new Preferences { Auto=auto.Checked, Tabs=tabs.Checked, Preview=preview.Checked,
                HoldMenu=holdMenu.Checked, MapButton=mapButton.Checked, ButtonLeft=buttonSide.SelectedIndex==1,
                ButtonOpacity=(int)opacity.Value, Language=language.SelectedIndex,
                Linked=linked.Checked, Fill=fill.Checked, Tips=tips.Checked, Gap=(int)gap.Value,
                Wheel=wheel.Checked, Swap=swap.Checked, Fit=a+16, Exchange=b+16, Skip=c+16,
                UndoKey=undo.SelectedIndex==0 ? 0 : 'A'+undo.SelectedIndex-1 },startup.Checked);
            Close();
        }
        catch (Exception ex) { MessageBox.Show(this,Ui.T("設定を保存できませんでした。","Couldn't save settings.")+"\n"+ex.Message,Text); }
    }
}
