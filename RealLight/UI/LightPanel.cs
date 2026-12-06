using System.Collections.Generic;
using ColossalFramework.UI;
using ModsLibCS1.UI;
using UnityEngine;

namespace RealLight.UI
{
    /// <summary>
    /// The in-game panel (F10): every setting of the light, judged against the city.
    /// </summary>
    /// <remarks>
    /// A tab per <see cref="PanelPage"/> with a row to draw (rows held off in this version,
    /// <see cref="Scope"/>, are not drawn):
    ///   Presets -- the look, the quality, the player's own presets (first since 2026-11-15).
    ///   Light   -- the sun, the light in the shade, surfaces, the air, the night, the shadows. A
    ///              status line at the top says what the mod is writing.
    ///   Sky     -- the sky as it is drawn: the horizon, the sun, the moon, the distance.
    ///   Picture -- Light and Shade's picture, the tone by the sun, sharpness, glare.
    ///   Unlock  -- what Light and Shade sets by default, handed back to the game and other mods.
    /// The master switch stands in the title bar, over every tab. The mod itself (language, keys,
    /// button, the panel's look, diagnostics, reset) is on the options page (<see cref="OptionsUI"/>)
    /// alone. Both UIs are drawn from <see cref="SettingsCatalog"/>.
    ///
    /// Every control comes from ModsLibCS1, in the look the "Panel look" row picks
    /// (<see cref="PanelLook"/>); Vanilla is the panel as it was before. In the new looks the tabs are
    /// icons. In every look the panel grows with the open tab (and with each heading opened) up to the
    /// screen's height, a taller tab scrolling inside it (ModsLibCS1's ScrollView) -- Real Glass's and
    /// RealFlag's way since 2026-11-15 (it was one height for every tab, the first tab's, at most 600:
    /// the author, "it's too small"). Each tab's headings fold (<see cref="RowList"/>). (Real Glass's GlassPanel.)
    /// </remarks>
    public class LightPanel : UIPanel
    {
        private const float PanelWidth = 620f;
        private const float PanelHeight = 408f;
        private const float TitleBarHeight = 40f;
        private const float TabHeight = 28f;

        /// <summary>The new looks' icon tabs: taller, for the bigger icons (Volumetric Weather's).</summary>
        private const float IconTabHeight = 36f;
        private const float Margin = 14f;

        /// <summary>Kept free above and below the panel when a tab is taller than the screen.</summary>
        private const float ScreenRoom = 20f;

        /// <summary>The master switch's room left of the close button.</summary>
        private const float CloseRoom = 44f;

        /// <summary>
        /// A tab's icon in the new looks: a Lucide name drawn into Resources/PanelIcons
        /// (THIRD-PARTY-NOTICES.md). Vanilla keeps the names, and so does a look whose sheet lacks one.
        /// </summary>
        private static string IconOf(PanelPage page)
        {
            switch (page)
            {
                case PanelPage.Presets: return "sliders-horizontal";
                case PanelPage.Light: return "sun";
                case PanelPage.Sky: return "cloud-sun";
                case PanelPage.Picture: return "image";
                case PanelPage.Camera: return "camera";
                case PanelPage.Performance: return "gauge";
                case PanelPage.Unlock: return "lock-open";
                default: return null;
            }
        }

        /// <summary>Where to open, when replacing a panel that was already on screen. Null = centred.</summary>
        public Vector3? InitialPosition;

        private Builder _ui;
        private Frame _frame;
        private TabStrip _tabs;
        private RowList _rows;

        /// <summary>The master switch's holder in the title bar, or null.</summary>
        private UIPanel _master;

        /// <summary>The alpha's amber icon left of the master switch (UI/Alpha.cs), or null.</summary>
        private UISprite _badge;

        /// <summary>The window the pages scroll in: as tall as the open tab, up to the screen.</summary>
        private ScrollView _scroll;

        /// <summary>The tallest the window may be: the screen's room.</summary>
        private float _mostWindow;

        private bool _vanilla;

        private readonly List<PanelPage> _tabPages = new List<PanelPage>();
        private readonly List<string> _tabNames = new List<string>();
        private readonly List<UIPanel> _pages = new List<UIPanel>();
        private readonly List<float> _contentHeights = new List<float>();
        private float _tabHeight = TabHeight;
        private int _selected;

        private const float RefreshInterval = 0.25f;
        private float _nextRefreshTime;

        private static LightPanel _instance;

        private float MinContentHeight
        {
            get { return PanelHeight - TitleBarHeight - _tabHeight - 2f * Margin; }
        }

        /// <summary>Re-reads every control, if the panel exists. Safe to call from anywhere.</summary>
        public static void RefreshOpenPanel()
        {
            if (_instance != null)
                _instance.RefreshValues();
        }

        public override void Start()
        {
            base.Start();

            _instance = this;

            _ui = PanelLook.NewBuilder();
            _vanilla = _ui.Skin == Skin.Vanilla;
            _tabHeight = _vanilla ? TabHeight : IconTabHeight;
            _rows = new RowList(_ui);
            _rows.PageResized = PageResized;

            size = new Vector2(PanelWidth, PanelHeight);
            canFocus = true;
            isInteractive = true;

            // Background, title, close button; dragging the title bar moves the whole panel.
            _frame = _ui.AddFrame(this, Alpha.On ? Mod.DisplayName + " " + Alpha.Tag : Mod.DisplayName, Hide);
            BuildMasterSwitch();
            if (Alpha.On)
                _badge = Alpha.AddBadge(this,(_master != null ? _master.relativePosition.x : PanelWidth - CloseRoom) - 8f, TitleBarHeight);

            List<string> icons = new List<string>();
            foreach (PanelPage page in SettingsCatalog.PanelTabs())
            {
                _tabPages.Add(page);
                _tabNames.Add(SettingsCatalog.TabName(page));
                icons.Add(IconOf(page));
            }

            // The new looks draw each tab as its icon, the open one's name beside the panel's title
            // (SelectPage); Vanilla: named tabs. The library gives an icon tab its name as a tooltip:
            // cleared, the alpha has none anywhere (2026-12-02; the alpha is Frosted glass, UI/PanelLook.cs).
            _tabs = _ui.AddTabStrip(this, new Vector3(Margin, TitleBarHeight + 2f), PanelWidth - 2f * Margin,
                _tabHeight, _tabNames, SelectPage, icons);
            foreach (UIButton tab in _tabs.Tabs)
                tab.tooltip = string.Empty;
            FitTabs();

            BuildScrollView();

            foreach (PanelPage page in _tabPages)
                _contentHeights.Add(_rows.Build(AddPage(), RowsOn(page), page + " tab"));

            FitWindow();
            SelectPage(0);

            if (InitialPosition.HasValue)
                relativePosition = InitialPosition.Value;
            else
                CenterOnScreen();

            Builder.KeepOnScreen(this);

            eventVisibilityChanged += (component, visible) =>
            {
                if (visible)
                    RefreshValues();
            };

            Log.Msg("panel built: " + _rows.Count + " controls over " + _pages.Count + " tabs (" + _ui.Skin + ")");
        }

        /// <summary>The rows a tab draws, in catalog order: not the held ones, not the master switch.</summary>
        private static IEnumerable<Row> RowsOn(PanelPage page)
        {
            foreach (Row row in SettingsCatalog.Rows)
            {
                if (row.Panel == page && !row.Held && !row.Master)
                    yield return row;
            }
        }

        /// <summary>
        /// The master switch (<see cref="Row.Master"/>) in the title bar, left of the close button, over
        /// every tab: off, nothing of Light and Shade's is drawn or held. On top of the frame's drag handle.
        /// </summary>
        private void BuildMasterSwitch()
        {
            foreach (Row row in SettingsCatalog.Rows)
            {
                if (!row.Master || row.Held || row.Bool == null)
                    continue;

                float name = Mathf.Ceil(_ui.NameWidth(row.Label)) + 4f;
                bool tickLeft = _ui.Theme.Toggle == ToggleShape.TickLeft;
                float width = tickLeft ? name + 30f : name + _ui.Theme.Gap + 40f;

                float labelWidth = _ui.LabelWidth;
                float resetColumn = _ui.ResetColumn;
                _ui.LabelWidth = name;
                _ui.ResetColumn = 0f;

                _master = AddUIComponent<UIPanel>();
                _master.size = new Vector2(width, 34f);
                _master.relativePosition = new Vector3(PanelWidth - CloseRoom - width, Mathf.Round((TitleBarHeight - 34f) * 0.5f));

                ToggleRow toggle = _rows.BuildLoose(_master, row);
                if (toggle != null && toggle.Line != null)
                    toggle.Line.isVisible = false;

                _ui.LabelWidth = labelWidth;
                _ui.ResetColumn = resetColumn;
                _master.BringToFront();
                return;
            }
        }

        /// <summary>
        /// The title and the open tab's name kept clear of the alpha's badge and the master switch: a
        /// centred title (Frosted) is moved left as far as it needs, never past the margin; what still
        /// does not fit ("LIGHT AND SHADE ALPHA  ·  PERFORMANCE") is drawn smaller until it does, as the tabs
        /// are (<see cref="FitTabs"/>). The library lays the title out again at the theme's size with
        /// each tab (Builder.SetSubtitle), so this starts from the theme's size every time.
        /// </summary>
        private void FitTitle()
        {
            if (_frame == null || _frame.Title == null || (_master == null && _badge == null))
                return;

            UILabel title = _frame.Title;
            // isVisibleSelf, not isVisible: the game's isVisible also asks the parents, and the panel is
            // built hidden, so the tab name read as hidden and only the title was fitted (2026-12-03).
            UILabel sub = _frame.Subtitle != null && _frame.Subtitle.isVisibleSelf && !string.IsNullOrEmpty(_frame.Subtitle.text)
                ? _frame.Subtitle : null;
            float scale = _ui.Theme.TitleScale;
            title.textScale = scale;
            if (sub != null)
                sub.textScale = scale;

            UIComponent first = _badge != null ? (UIComponent)_badge : _master;
            float room = first.relativePosition.x - 8f;
            UILabel last = sub ?? title;
            float right = last.relativePosition.x + last.width;
            if (right <= room)
                return;

            float shift = Mathf.Min(right - room, Mathf.Max(0f, title.relativePosition.x - Margin));
            title.relativePosition -= new Vector3(shift, 0f);
            if (_frame.Subtitle != null)
                _frame.Subtitle.relativePosition -= new Vector3(shift, 0f);
            right -= shift;
            if (right <= room)
                return;

            // Still too wide: each label's width = its text (in proportion to the scale) + a fixed part
            // (the padding and the letter spacing), so the scale that fits is found in one step.
            float text = _ui.Measure(title.text, scale) + (sub != null ? _ui.Measure(sub.text, scale) : 0f);
            float total = title.width + (sub != null ? sub.width : 0f);
            float avail = room - title.relativePosition.x;
            float fixedPart = total - text;
            if (text <= 0f || avail <= fixedPart)
                return;

            float fit = scale * (avail - fixedPart) / text;
            title.textScale = fit;
            title.width = Mathf.Ceil(title.width - _ui.Measure(title.text, scale) + _ui.Measure(title.text, fit));
            if (sub != null)
            {
                sub.textScale = fit;
                sub.width = Mathf.Ceil(sub.width - _ui.Measure(sub.text, scale) + _ui.Measure(sub.text, fit));
                sub.relativePosition = new Vector3(title.relativePosition.x + title.width, sub.relativePosition.y);
            }

            if (Log.Detailed)
                Log.Detail("panel: title drawn at " + (100f * fit / scale).ToString("F0") + "% to fit left of the switch (" +
                           avail.ToString("F0") + " px)");
        }

        /// <summary>
        /// A tab name wider than its tab is drawn smaller until it fits (a translation, or capitals
        /// where the icons are missing): a button clips what runs past its edge.
        /// </summary>
        private void FitTabs()
        {
            foreach (UIButton tab in _tabs.Tabs)
            {
                if (string.IsNullOrEmpty(tab.text))
                    continue;

                float room = tab.width - 8f;
                float wide = _ui.Measure(tab.text, tab.textScale) + tab.characterSpacing * tab.text.Length;
                if (wide > room && wide > 0f)
                {
                    float scale = tab.textScale * room / wide;
                    Log.Msg("panel: tab '" + tab.text + "' drawn at " + (100f * scale / tab.textScale).ToString("F0") +
                            "% to fit its " + tab.width.ToString("F0") + " px");
                    tab.textScale = scale;
                }
            }
        }

        /// <summary>
        /// Keeps the status line, the greyed-out rows and the values current. All three depend on
        /// things the panel does not own: the light, switches on another tab, and the options page,
        /// which can change a setting while this panel stays open behind it.
        /// </summary>
        public override void Update()
        {
            base.Update();

            if (!isVisible || Time.time < _nextRefreshTime)
                return;

            _nextRefreshTime = Time.time + RefreshInterval;
            _rows.UpdateStatus();
            RefreshValues();
        }

        /// <summary>Re-reads every control from its setting.</summary>
        public void RefreshValues()
        {
            if (_rows == null)
                return;

            int touched = _rows.RefreshValues();
            if (touched > 0 && Log.Detailed)
                Log.Detail("panel: refreshed " + _rows.Count + " controls, " + touched + " had changed");
        }

        /// <summary>
        /// The window the pages scroll in: as wide as the pages, its bar in the right margin, at first
        /// as high as the screen allows -- the most it gets; <see cref="FitToPage"/> sets its height to
        /// each tab's.
        /// </summary>
        private void BuildScrollView()
        {
            float top = TitleBarHeight + _tabHeight + Margin;
            UIView view = GetUIView();
            float window = Mathf.Floor((view != null ? view.fixedHeight : 1080f) - 2f * ScreenRoom - top - Margin);
            window = Mathf.Max(window, MinContentHeight);
            _mostWindow = window;

            height = top + window + Margin;
            _scroll = _ui.AddScrollView(this, new Vector3(Margin, top), new Vector2(PanelWidth - 2f * Margin, window),
                PanelWidth - Margin + 4f);
        }

        /// <summary>
        /// For the log: each tab as tall as its rows (<see cref="FitToPage"/>), up to the screen; which
        /// ones scroll, as they open.
        /// </summary>
        private void FitWindow()
        {
            if (_contentHeights.Count == 0)
                return;

            var heights = new List<string>();
            for (int i = 0; i < _contentHeights.Count; i++)
                heights.Add(_tabPages[i] + " " + _contentHeights[i].ToString("F0") + (_contentHeights[i] > _mostWindow + 0.5f ? " (scrolls)" : ""));
            Log.Msg("panel: each tab as tall as its rows, at most " + _mostWindow.ToString("F0") + " (the screen): " +
                    string.Join(", ", heights.ToArray()) + (_scroll.Bar == null ? " (no bar: the library's sheet is missing)" : ""));
        }

        private UIPanel AddPage()
        {
            UIPanel page = _scroll.AddPage();
            _pages.Add(page);
            return page;
        }

        private void SelectPage(int index)
        {
            _selected = index;
            for (int i = 0; i < _pages.Count; i++)
                _pages[i].isVisible = i == index;

            _tabs.Select(index);
            _ui.SetSubtitle(_frame, _tabNames[index]);
            FitTitle();

            // The window takes the tab's height; what the screen can't hold scrolls.
            FitToPage(index);
            _pages[index].height = Mathf.Max(_contentHeights[index], _scroll.Viewport.height);
            _scroll.Show(_pages[index], _contentHeights[index]);

            Builder.KeepOnScreen(this);
        }

        /// <summary>
        /// The window as tall as the selected page needs, never shorter than it started, never taller
        /// than the screen allows (<see cref="_mostWindow"/>): the rest of a taller tab scrolls.
        /// </summary>
        private void FitToPage(int index)
        {
            float window = Mathf.Min(Mathf.Max(MinContentHeight, Mathf.Ceil(_contentHeights[index])), _mostWindow);
            _scroll.Resize(window);
            height = TitleBarHeight + _tabHeight + 2f * Margin + window;
        }

        /// <summary>
        /// A page's rows were folded, opened, shown or hidden (<see cref="RowList.PageResized"/>). The
        /// open page: the panel grows or shrinks with it, up to the screen, its scrolling follows, and a
        /// group just opened is scrolled into view.
        /// </summary>
        private void PageResized(int index, float content, float revealTop, float revealBottom)
        {
            if (index < 0 || index >= _contentHeights.Count)
                return;

            _contentHeights[index] = content;
            if (index != _selected)
                return;

            FitToPage(index);
            Builder.KeepOnScreen(this);
            _pages[index].height = Mathf.Max(content, _scroll.Viewport.height);
            _scroll.SetHeight(content);
            if (revealTop >= 0f)
                _scroll.Reveal(revealTop, revealBottom);
        }

        private void CenterOnScreen()
        {
            UIView view = GetUIView();
            relativePosition = new Vector3(
                Mathf.Floor((view.fixedWidth - PanelWidth) / 2f),
                Mathf.Floor((view.fixedHeight - height) / 2f));
        }

        public override void OnDestroy()
        {
            if (_instance == this)
                _instance = null;

            base.OnDestroy();
        }
    }
}
