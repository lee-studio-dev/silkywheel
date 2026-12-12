namespace SilkyWheel;

/// <summary>设置对话框（编辑副本，确定后由调用方 CopyFrom）。</summary>
public sealed class SettingsForm : Form
{
    public AppSettings Result { get; }

    private static readonly Color BgCanvas = Color.FromArgb(245, 246, 248);
    private static readonly Color BgCard = Color.White;
    private static readonly Color BorderSubtle = Color.FromArgb(224, 228, 235);
    private static readonly Color TextPrimary = Color.FromArgb(28, 32, 38);
    private static readonly Color TextMuted = Color.FromArgb(110, 118, 129);
    private static readonly Color AccentBlue = Color.FromArgb(37, 99, 235);
    private static readonly Color AccentBlueHover = Color.FromArgb(29, 78, 216);
    private static readonly Color BtnHover = Color.FromArgb(241, 245, 249);
    private static readonly Color BtnBorder = Color.FromArgb(203, 213, 225);

    private readonly NumericUpDown _step, _anim, _easing, _accelDelta, _accelMax;
    private readonly CheckBox _enabled, _horiz, _reverse, _touchpad, _startup;
    private readonly TextBox _hotkeyBox;
    private readonly ListBox _apps;
    private readonly TextBox _appInput;
    private readonly ListView _overrides;
    private readonly TextBox _ovrAppInput;
    private readonly NumericUpDown _ovrStepInput;

    public SettingsForm(AppSettings current)
    {
        Result = current.Clone();

        Text = "SilkyWheel 平滑滚动设置";
        Font = new Font("Microsoft YaHei UI", 9f);
        Icon = AppIcon.Create();
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = true;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = BgCanvas;
        ForeColor = TextPrimary;
        ClientSize = new Size(660, 740);
        MinimumSize = new Size(580, 660);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(16, 14, 16, 14),
            BackColor = BgCanvas
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // —— 卡片 1：滚动距离与动画 ——
        var cardAnim = CreateCard("滚动距离与动画", out var bodyAnim);
        var tAnim = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 0,
            BackColor = BgCard,
            Margin = new Padding(0)
        };
        tAnim.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tAnim.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
        tAnim.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _step = Num(20, 400, 10, current.StepSizePx);
        _anim = Num(0, 800, 10, current.AnimationMs);
        _easing = Num(0, 100, 5, (int)Math.Round(current.Easing * 100));
        _accelDelta = Num(0, 300, 5, current.AccelerationDeltaMs);
        _accelMax = new NumericUpDown
        {
            Minimum = 1.0m,
            Maximum = 6.0m,
            DecimalPlaces = 1,
            Increment = 0.1m,
            Value = MathUtil.Clamp((decimal)current.AccelerationMax, 1.0m, 6.0m),
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 0, 4)
        };
        AddRow(tAnim, "滚动距离（像素/格）", _step, "75 ≈ 系统默认 2～3 行");
        AddRow(tAnim, "动画时长（毫秒）", _anim, "0 表示不平滑、直接透传");
        AddRow(tAnim, "缓动强度（0-100）", _easing, "越大越“先快后慢”");
        AddRow(tAnim, "加速判定间隔（毫秒）", _accelDelta, "连续滚动快于此间隔则加速");
        AddRow(tAnim, "加速最大倍数", _accelMax, "1.0 表示不加速");
        bodyAnim.Controls.Add(tAnim);
        root.Controls.Add(cardAnim, 0, 0);

        // —— 卡片 2：行为与全局快捷键 ——
        var cardBehave = CreateCard("行为与快捷键", out var bodyBehave);
        var behaveStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = BgCard,
            Margin = new Padding(0)
        };
        behaveStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        behaveStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        behaveStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var tBehave = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = BgCard,
            Margin = new Padding(0)
        };
        tBehave.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        tBehave.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        _enabled = Check("启用平滑滚动", current.Enabled);
        _horiz = Check("横向平滑（Shift + 滚轮）", current.HorizontalSmoothing);
        _reverse = Check("反向滚动", current.ReverseDirection);
        _touchpad = Check("忽略触控板（细粒度增量）", current.IgnoreTouchpad);
        _startup = Check("开机自动启动", current.StartWithWindows);

        tBehave.Controls.Add(_enabled, 0, 0);
        tBehave.Controls.Add(_horiz, 1, 0);
        tBehave.Controls.Add(_reverse, 0, 1);
        tBehave.Controls.Add(_touchpad, 1, 1);
        tBehave.Controls.Add(_startup, 0, 2);

        var hotkeyRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = BgCard,
            Margin = new Padding(0, 8, 0, 0)
        };
        hotkeyRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        hotkeyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        hotkeyRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var lblHotkey = new Label
        {
            Text = "全局开关快捷键：",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = TextPrimary,
            Margin = new Padding(0, 7, 10, 4)
        };
        _hotkeyBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            ReadOnly = true,
            BackColor = Color.FromArgb(250, 251, 252),
            Text = current.HotkeyToggle ?? "",
            Margin = new Padding(0, 4, 10, 4)
        };
        Native.SetPlaceholder(_hotkeyBox, "点击后按下组合键（如 Ctrl+Alt+S），Backspace 清除");
        _hotkeyBox.KeyDown += (_, e) =>
        {
            e.SuppressKeyPress = true;
            if (e.KeyCode is Keys.Back or Keys.Delete or Keys.Escape)
            {
                _hotkeyBox.Text = "";
                return;
            }
            if (HotkeySpec.TryFromKeyEvent(e, out string formatted))
                _hotkeyBox.Text = formatted;
        };
        var btnClearHotkey = MakeButton("清除", primary: false, minWidth: 72);
        btnClearHotkey.Margin = new Padding(0);
        btnClearHotkey.Click += (_, _) => _hotkeyBox.Text = "";

        hotkeyRow.Controls.Add(lblHotkey, 0, 0);
        hotkeyRow.Controls.Add(_hotkeyBox, 1, 0);
        hotkeyRow.Controls.Add(btnClearHotkey, 2, 0);

        behaveStack.Controls.Add(tBehave, 0, 0);
        behaveStack.Controls.Add(hotkeyRow, 0, 1);
        bodyBehave.Controls.Add(behaveStack);
        root.Controls.Add(cardBehave, 0, 1);

        // —— 卡片 3：应用规则（TabControl：排除列表 + 按应用自定义步长） ——
        var cardApps = CreateCard("应用规则（按程序禁用平滑或单独调整步长）", out var bodyApps, fill: true);
        var tabs = new TabControl { Dock = DockStyle.Fill, Margin = new Padding(0) };

        // Tab 1: 排除列表
        var tabExcl = new TabPage("排除列表（禁用平滑）") { BackColor = BgCard, Padding = new Padding(8) };
        var layApps = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = BgCard,
            Margin = new Padding(0)
        };
        layApps.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layApps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layApps.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layApps.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _apps = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            BorderStyle = BorderStyle.FixedSingle,
            SelectionMode = SelectionMode.MultiExtended,
            BackColor = Color.FromArgb(250, 251, 252),
            ForeColor = TextPrimary,
            Margin = new Padding(0, 0, 10, 0)
        };
        foreach (var a in Result.DisabledApps) _apps.Items.Add(a);

        var side = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            Dock = DockStyle.Top,
            WrapContents = false,
            BackColor = BgCard,
            Margin = new Padding(0)
        };
        var btnPick = MakeButton("从运行中程序选择…", primary: false, minWidth: 160);
        btnPick.Margin = new Padding(0, 0, 0, 8);
        btnPick.Click += (_, _) => PickRunningApps();

        var btnBrowse = MakeButton("浏览 .exe 文件…", primary: false, minWidth: 160);
        btnBrowse.Margin = new Padding(0, 0, 0, 8);
        btnBrowse.Click += (_, _) => BrowseExe();

        var btnDel = MakeButton("删除选中", primary: false, minWidth: 160);
        btnDel.Margin = new Padding(0);
        btnDel.Click += (_, _) => RemoveSelectedApps();

        side.Controls.AddRange(new Control[] { btnPick, btnBrowse, btnDel });

        var inputBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            BackColor = BgCard,
            Margin = new Padding(0, 8, 0, 0)
        };
        inputBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inputBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _appInput = new TextBox
        {
            Dock = DockStyle.Fill,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 3, 10, 3)
        };
        Native.SetPlaceholder(_appInput, "手动输入进程名，如 Snipaste.exe 或 game");
        _appInput.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                AddAppFromInput();
            }
        };
        var btnAdd = MakeButton("添加", primary: false, minWidth: 86);
        btnAdd.Margin = new Padding(0);
        btnAdd.Click += (_, _) => AddAppFromInput();

        inputBar.Controls.Add(_appInput, 0, 0);
        inputBar.Controls.Add(btnAdd, 1, 0);

        layApps.Controls.Add(_apps, 0, 0);
        layApps.Controls.Add(side, 1, 0);
        layApps.Controls.Add(inputBar, 0, 1);
        layApps.SetColumnSpan(inputBar, 2);
        tabExcl.Controls.Add(layApps);

        // Tab 2: 按应用自定义步长
        var tabOvr = new TabPage("按应用自定义步长") { BackColor = BgCard, Padding = new Padding(8) };
        var layOvr = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = BgCard,
            Margin = new Padding(0)
        };
        layOvr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layOvr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layOvr.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layOvr.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _overrides = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(250, 251, 252),
            ForeColor = TextPrimary,
            Margin = new Padding(0, 0, 10, 0)
        };
        _overrides.Columns.Add("程序名", 210);
        _overrides.Columns.Add("滚动距离（像素/格）", 150);
        foreach (var kv in Result.AppStepOverrides.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            UpsertOverrideItem(kv.Key, kv.Value);

        var sideOvr = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            Dock = DockStyle.Top,
            WrapContents = false,
            BackColor = BgCard,
            Margin = new Padding(0)
        };
        var btnPickOvr = MakeButton("从运行中程序选择…", primary: false, minWidth: 160);
        btnPickOvr.Margin = new Padding(0, 0, 0, 8);
        btnPickOvr.Click += (_, _) => PickRunningAppsForOverride();

        var btnDelOvr = MakeButton("删除选中", primary: false, minWidth: 160);
        btnDelOvr.Margin = new Padding(0);
        btnDelOvr.Click += (_, _) =>
        {
            foreach (ListViewItem it in _overrides.SelectedItems.Cast<ListViewItem>().ToArray())
                _overrides.Items.Remove(it);
        };
        sideOvr.Controls.AddRange(new Control[] { btnPickOvr, btnDelOvr });

        var ovrBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            AutoSize = true,
            BackColor = BgCard,
            Margin = new Padding(0, 8, 0, 0)
        };
        ovrBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ovrBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ovrBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        ovrBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _ovrAppInput = new TextBox
        {
            Dock = DockStyle.Fill,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 4, 8, 4)
        };
        Native.SetPlaceholder(_ovrAppInput, "进程名，如 chrome.exe");
        var lblPx = new Label
        {
            Text = "步长:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = TextMuted,
            Margin = new Padding(0, 7, 4, 4)
        };
        _ovrStepInput = Num(20, 400, 5, current.StepSizePx);
        _ovrStepInput.Dock = DockStyle.Fill;
        _ovrStepInput.Margin = new Padding(0, 4, 8, 4);

        _overrides.SelectedIndexChanged += (_, _) =>
        {
            if (_overrides.SelectedItems.Count > 0)
            {
                var it = _overrides.SelectedItems[0];
                _ovrAppInput.Text = it.Text;
                if (it.Tag is int px) _ovrStepInput.Value = MathUtil.Clamp(px, 20, 400);
            }
        };

        var btnAddOvr = MakeButton("添加/更新", primary: false, minWidth: 94);
        btnAddOvr.Margin = new Padding(0);
        btnAddOvr.Click += (_, _) =>
        {
            UpsertOverrideItem(_ovrAppInput.Text, (int)_ovrStepInput.Value);
            _ovrAppInput.Clear();
            _ovrAppInput.Focus();
        };
        _ovrAppInput.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                btnAddOvr.PerformClick();
            }
        };

        ovrBar.Controls.Add(_ovrAppInput, 0, 0);
        ovrBar.Controls.Add(lblPx, 1, 0);
        ovrBar.Controls.Add(_ovrStepInput, 2, 0);
        ovrBar.Controls.Add(btnAddOvr, 3, 0);

        layOvr.Controls.Add(_overrides, 0, 0);
        layOvr.Controls.Add(sideOvr, 1, 0);
        layOvr.Controls.Add(ovrBar, 0, 1);
        layOvr.SetColumnSpan(ovrBar, 2);
        tabOvr.Controls.Add(layOvr);

        tabs.TabPages.Add(tabExcl);
        tabs.TabPages.Add(tabOvr);
        bodyApps.Controls.Add(tabs);
        root.Controls.Add(cardApps, 0, 2);

        // —— 底部操作栏 ——
        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            BackColor = BgCanvas,
            Margin = new Padding(0, 12, 0, 0)
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var btnDefault = MakeButton("恢复默认", primary: false, minWidth: 96);
        btnDefault.Margin = new Padding(0);
        btnDefault.Click += (_, _) => RestoreDefaults();

        var rightBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = false,
            BackColor = BgCanvas,
            Margin = new Padding(0)
        };
        var btnOk = MakeButton("保存", primary: true, minWidth: 96);
        btnOk.DialogResult = DialogResult.OK;
        btnOk.Margin = new Padding(10, 0, 0, 0);
        btnOk.Click += (_, _) => Collect();

        var btnCancel = MakeButton("取消", primary: false, minWidth: 92);
        btnCancel.DialogResult = DialogResult.Cancel;
        btnCancel.Margin = new Padding(0);

        rightBtns.Controls.AddRange(new Control[] { btnOk, btnCancel });
        bottom.Controls.Add(btnDefault, 0, 0);
        bottom.Controls.Add(rightBtns, 1, 0);
        root.Controls.Add(bottom, 0, 3);

        Controls.Add(root);
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        // 在完成 DPI 缩放和布局后动态计算精确的最小窗口尺寸，保证列表和侧边按钮永不被压扁隐藏
        Load += (_, _) =>
        {
            PerformLayout();
            int chromeH = Height - ClientSize.Height;
            int chromeW = Width - ClientSize.Width;
            int tabStripH = 42;
            int minAppsBodyH = Math.Max(side.PreferredSize.Height, 120) + inputBar.PreferredSize.Height + inputBar.Margin.Vertical + tabStripH + 20;
            int cardAppsHeaderH = cardApps.Padding.Vertical + 32;
            int minClientH =
                root.Padding.Vertical +
                cardAnim.Height + cardAnim.Margin.Vertical +
                cardBehave.Height + cardBehave.Margin.Vertical +
                cardAppsHeaderH + minAppsBodyH + cardApps.Margin.Vertical +
                bottom.Height + bottom.Margin.Vertical;

            int minClientW = Math.Max(580, cardAnim.PreferredSize.Width + root.Padding.Horizontal);
            int maxWorkH = Screen.FromControl(this).WorkingArea.Height - 32;
            int finalMinH = Math.Min(minClientH + chromeH, maxWorkH);
            int finalMinW = minClientW + chromeW;

            MinimumSize = new Size(finalMinW, finalMinH);
            if (Height < finalMinH + 30) Height = Math.Min(finalMinH + 40, maxWorkH);
            if (Width < finalMinW) Width = finalMinW;
        };
    }

    private static Panel CreateCard(string title, out Panel body, bool fill = false)
    {
        var card = new Panel
        {
            Dock = fill ? DockStyle.Fill : DockStyle.Top,
            AutoSize = !fill,
            BackColor = BgCard,
            Padding = new Padding(16, 12, 16, 14),
            Margin = new Padding(0, 0, 0, 12)
        };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderSubtle, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        card.Resize += (_, _) => card.Invalidate();

        var container = new TableLayoutPanel
        {
            Dock = fill ? DockStyle.Fill : DockStyle.Top,
            AutoSize = !fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = BgCard,
            Margin = new Padding(0)
        };
        container.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        container.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        container.RowStyles.Add(fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

        var lbl = new Label
        {
            Text = title,
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10)
        };

        body = new Panel
        {
            Dock = fill ? DockStyle.Fill : DockStyle.Top,
            AutoSize = !fill,
            BackColor = BgCard,
            Margin = new Padding(0)
        };

        container.Controls.Add(lbl, 0, 0);
        container.Controls.Add(body, 0, 1);
        card.Controls.Add(container);
        return card;
    }

    private static Button MakeButton(string text, bool primary, int minWidth)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(minWidth, 34),
            Padding = new Padding(12, 4, 12, 4),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            TextAlign = ContentAlignment.MiddleCenter,
            UseVisualStyleBackColor = false
        };
        if (primary)
        {
            b.BackColor = AccentBlue;
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = AccentBlueHover;
            b.FlatAppearance.MouseDownBackColor = AccentBlueHover;
        }
        else
        {
            b.BackColor = Color.White;
            b.ForeColor = TextPrimary;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = BtnBorder;
            b.FlatAppearance.MouseOverBackColor = BtnHover;
            b.FlatAppearance.MouseDownBackColor = BorderSubtle;
        }
        return b;
    }

    private static void AddRow(TableLayoutPanel t, string label, Control ctl, string hint)
    {
        int r = t.RowCount = t.RowCount + 1;
        t.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = TextPrimary,
            Margin = new Padding(0, 6, 14, 6)
        }, 0, r - 1);
        ctl.Dock = DockStyle.Fill;
        t.Controls.Add(ctl, 1, r - 1);
        t.Controls.Add(new Label
        {
            Text = hint,
            AutoSize = true,
            ForeColor = TextMuted,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(14, 6, 0, 6)
        }, 2, r - 1);
    }

    private static NumericUpDown Num(int min, int max, int step, int value) => new()
    {
        Minimum = min,
        Maximum = max,
        Increment = step,
        Value = MathUtil.Clamp(value, min, max),
        Margin = new Padding(0, 4, 0, 4)
    };

    private static CheckBox Check(string text, bool value) => new()
    {
        Text = text,
        Checked = value,
        AutoSize = true,
        ForeColor = TextPrimary,
        Margin = new Padding(0, 4, 12, 4)
    };

    private void AddAppItem(string? raw)
    {
        string? exe = AppSettings.NormalizeAppName(raw);
        if (exe == null) return;
        foreach (var item in _apps.Items)
            if (string.Equals(item?.ToString(), exe, StringComparison.OrdinalIgnoreCase)) return;
        _apps.Items.Add(exe);
    }

    private void AddAppFromInput()
    {
        AddAppItem(_appInput.Text);
        _appInput.Clear();
        _appInput.Focus();
    }

    private void PickRunningApps()
    {
        var existing = new HashSet<string>(
            _apps.Items.Cast<object>().Select(o => o.ToString() ?? ""),
            StringComparer.OrdinalIgnoreCase);

        using var dlg = new RunningAppsDialog(existing, "勾选要禁用平滑滚动的程序（已排除的程序默认已勾上）：");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        foreach (var exe in dlg.SelectedApps) AddAppItem(exe);
    }

    private void PickRunningAppsForOverride()
    {
        var existing = new HashSet<string>(
            _overrides.Items.Cast<ListViewItem>().Select(i => i.Text),
            StringComparer.OrdinalIgnoreCase);

        using var dlg = new RunningAppsDialog(existing, "勾选要自定义滚动步长的程序（将套用下方步长值）：");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        int stepPx = (int)_ovrStepInput.Value;
        foreach (var exe in dlg.SelectedApps) UpsertOverrideItem(exe, stepPx);
    }

    private void UpsertOverrideItem(string? rawApp, int stepPx)
    {
        string? exe = AppSettings.NormalizeAppName(rawApp);
        if (exe == null) return;
        stepPx = MathUtil.Clamp(stepPx, 20, 400);

        foreach (ListViewItem item in _overrides.Items)
        {
            if (string.Equals(item.Text, exe, StringComparison.OrdinalIgnoreCase))
            {
                item.SubItems[1].Text = $"{stepPx} px";
                item.Tag = stepPx;
                return;
            }
        }
        var added = new ListViewItem(new[] { exe, $"{stepPx} px" }) { Tag = stepPx };
        _overrides.Items.Add(added);
    }

    private void BrowseExe()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "选择要排除平滑滚动的程序",
            Filter = "应用程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        foreach (var path in dlg.FileNames) AddAppItem(path);
    }

    private void RemoveSelectedApps()
    {
        for (int i = _apps.SelectedIndices.Count - 1; i >= 0; i--)
            _apps.Items.RemoveAt(_apps.SelectedIndices[i]);
    }

    private void RestoreDefaults()
    {
        var d = new AppSettings();
        _step.Value = d.StepSizePx;
        _anim.Value = d.AnimationMs;
        _easing.Value = (decimal)(d.Easing * 100);
        _accelDelta.Value = d.AccelerationDeltaMs;
        _accelMax.Value = (decimal)d.AccelerationMax;
        _enabled.Checked = d.Enabled;
        _horiz.Checked = d.HorizontalSmoothing;
        _reverse.Checked = d.ReverseDirection;
        _touchpad.Checked = d.IgnoreTouchpad;
        _startup.Checked = d.StartWithWindows;
        _hotkeyBox.Text = d.HotkeyToggle ?? "";
        _apps.Items.Clear();
        foreach (var a in d.DisabledApps) _apps.Items.Add(a);
        _overrides.Items.Clear();
    }

    private void Collect()
    {
        Result.StepSizePx = (int)_step.Value;
        Result.AnimationMs = (int)_anim.Value;
        Result.Easing = (double)_easing.Value / 100.0;
        Result.AccelerationDeltaMs = (int)_accelDelta.Value;
        Result.AccelerationMax = (double)_accelMax.Value;
        Result.Enabled = _enabled.Checked;
        Result.HorizontalSmoothing = _horiz.Checked;
        Result.ReverseDirection = _reverse.Checked;
        Result.IgnoreTouchpad = _touchpad.Checked;
        Result.StartWithWindows = _startup.Checked;
        Result.HotkeyToggle = string.IsNullOrWhiteSpace(_hotkeyBox.Text) ? null : _hotkeyBox.Text.Trim();
        Result.DisabledApps = _apps.Items.Cast<object>().Select(o => o.ToString() ?? "").Where(s => s.Length > 0).ToList();
        Result.AppStepOverrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (ListViewItem item in _overrides.Items)
        {
            if (!string.IsNullOrWhiteSpace(item.Text) && item.Tag is int px)
                Result.AppStepOverrides[item.Text] = px;
        }
        Result.Normalize();
    }
}

/// <summary>弹窗列出当前所有运行中的带窗口程序，支持勾选添加与随意缩放。</summary>
internal sealed class RunningAppsDialog : Form
{
    private readonly CheckedListBox _list;
    private readonly HashSet<string> _alreadyExcluded;
    private List<(string ExeName, string Title)> _entries = new();

    public List<string> SelectedApps { get; } = new();

    public RunningAppsDialog(HashSet<string> alreadyExcluded, string prompt = "勾选要添加的程序：")
    {
        _alreadyExcluded = alreadyExcluded;

        Text = "选择运行中的程序";
        Font = new Font("Microsoft YaHei UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(245, 246, 248);
        ClientSize = new Size(500, 440);
        MinimumSize = new Size(420, 340);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(14),
            BackColor = BackColor
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(new Label
        {
            Text = prompt,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8)
        }, 0, 0);

        _list = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            IntegralHeight = false,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.White
        };
        root.Controls.Add(_list, 0, 1);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, 10, 0, 0),
            BackColor = BackColor
        };
        var btnOk = MakeDialogBtn("添加勾选", primary: true, minWidth: 96);
        btnOk.DialogResult = DialogResult.OK;
        btnOk.Margin = new Padding(8, 0, 0, 0);
        btnOk.Click += (_, _) =>
        {
            SelectedApps.Clear();
            foreach (int idx in _list.CheckedIndices)
                if (idx >= 0 && idx < _entries.Count) SelectedApps.Add(_entries[idx].ExeName);
        };

        var btnCancel = MakeDialogBtn("取消", primary: false, minWidth: 86);
        btnCancel.DialogResult = DialogResult.Cancel;
        btnCancel.Margin = new Padding(8, 0, 0, 0);

        var btnRefresh = MakeDialogBtn("刷新列表", primary: false, minWidth: 92);
        btnRefresh.Margin = new Padding(0);
        btnRefresh.Click += (_, _) => LoadApps();

        bottom.Controls.AddRange(new Control[] { btnOk, btnCancel, btnRefresh });
        root.Controls.Add(bottom, 0, 2);

        Controls.Add(root);
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        LoadApps();
    }

    private static Button MakeDialogBtn(string text, bool primary, int minWidth)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(minWidth, 34),
            Padding = new Padding(12, 4, 12, 4),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            TextAlign = ContentAlignment.MiddleCenter,
            UseVisualStyleBackColor = false
        };
        if (primary)
        {
            b.BackColor = Color.FromArgb(37, 99, 235);
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(29, 78, 216);
        }
        else
        {
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(28, 32, 38);
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(241, 245, 249);
        }
        return b;
    }

    private void LoadApps()
    {
        _list.Items.Clear();
        _entries = ProcInfo.GetRunningApps();
        foreach (var (exe, title) in _entries)
        {
            string shortTitle = title.Length > 40 ? title.Substring(0, 40) + "…" : title;
            string label = string.Equals(title, Path.GetFileNameWithoutExtension(exe), StringComparison.OrdinalIgnoreCase)
                ? exe
                : $"{exe}  —  {shortTitle}";
            int idx = _list.Items.Add(label);
            if (_alreadyExcluded.Contains(exe)) _list.SetItemChecked(idx, true);
        }
    }
}
