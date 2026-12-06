using ColossalFramework;
using ColossalFramework.Globalization;
using ColossalFramework.UI;
using RealLight.Lighting;
using RealLight.UI;
using UnityEngine;

namespace RealLight
{
    /// <summary>
    /// One per loaded city: watches the keys, owns the panel and its button, and starts the light
    /// (<see cref="LightController"/>) on the same GameObject. (Real Glass's controller.)
    /// </summary>
    public class ModController : MonoBehaviour
    {
        public static ModController Instance { get; private set; }

        private LightPanel _panel;
        private ModButton _hudButton;
        private bool _hotkeyWasDown;
        private bool _toggleKeyWasDown;

        /// <summary>Rebuilds the button after the Unified UI preference changes.</summary>
        public static void RefreshButton()
        {
            if (Instance != null)
                Instance.BuildButton();
        }

        /// <summary>Rebuilds the in-game panel after a change of language. Safe with no city loaded.</summary>
        public static void RebuildPanel()
        {
            if (Instance != null)
                Instance.CreatePanel();
        }

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            Settings.Init();
            Log.ReportLevel();
            SystemReport.Write();
            SettingsCatalog.LogLayout();

            CreatePanel();

            LocaleManager.eventLocaleChanged += OnLocaleChanged;

            gameObject.AddComponent<LightController>();

            BuildButton();
        }

        /// <summary>
        /// Creates the panel, replacing the one that exists: the replacement opens where the old
        /// one stood and stays open if it was.
        /// </summary>
        private void CreatePanel()
        {
            bool wasVisible = false;
            Vector3? position = null;

            if (_panel != null)
            {
                wasVisible = _panel.isVisible;
                position = _panel.relativePosition;
                _panel.eventVisibilityChanged -= OnPanelVisibilityChanged;
                Destroy(_panel.gameObject);
            }

            _panel = UIView.GetAView().AddUIComponent(typeof(LightPanel)) as LightPanel;
            if (_panel == null)
                return;

            _panel.InitialPosition = position;

            if (wasVisible)
            {
                _panel.Show();
                KeepModalOnTop();
            }
            else
            {
                _panel.Hide();
            }

            _panel.eventVisibilityChanged += OnPanelVisibilityChanged;
            UUIIntegration.SetPressed(wasVisible);
        }

        /// <summary>
        /// Puts the open modal (the options screen) and its dimming layer back above our rebuilt
        /// panel (UIView.BringToFront's IL, Volumetric Weather).
        /// </summary>
        private static void KeepModalOnTop()
        {
            try
            {
                UIComponent modal = UIView.GetModalComponent();
                if (modal == null)
                    return;

                UIComponent root = modal.GetRootContainer() ?? modal;
                UIComponent effect = UIView.GetAView().panelsLibraryModalEffect;

                if (effect != null && effect != root && effect.isVisible)
                    effect.BringToFront();

                root.BringToFront();
            }
            catch (System.Exception e)
            {
                Log.Warn("panel: could not keep the options screen on top: " + e.Message);
            }
        }

        private void Update()
        {
            // Don't steal a key while a text field has focus or a modal is up.
            if (UIView.HasModalInput() || UIView.HasInputFocus())
            {
                _hotkeyWasDown = false;
                _toggleKeyWasDown = false;
                return;
            }

            // The on/off key, for comparing with the game's own light: never Unified UI's.
            bool toggleDown = IsHotkeyDown(Settings.ToggleKey);
            if (toggleDown && !_toggleKeyWasDown && Settings.LightEnabled != null)
            {
                Settings.LightEnabled.value = !Settings.LightEnabled.value;
                Log.Msg("setting: RealLight = " + (Settings.LightEnabled.value ? "ON" : "off") + " (the on/off key)");
                LightController.SettingsChanged();
                SettingsCatalog.RefreshAllUIs();
            }
            _toggleKeyWasDown = toggleDown;

            // When the button is registered, Unified UI owns the panel's key.
            if (UUIIntegration.IsRegistered)
                return;

            bool down = IsHotkeyDown(Settings.PanelKey);
            if (down && !_hotkeyWasDown)
                SetPanelVisible(_panel != null && !_panel.isVisible);

            _hotkeyWasDown = down;
        }

        private static bool IsHotkeyDown(SavedInputKey key)
        {
            if (key == null || key.Key == KeyCode.None)
                return false;

            bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

            return Input.GetKey(key.Key)
                && control == key.Control
                && shift == key.Shift
                && alt == key.Alt;
        }

        /// <summary>
        /// No button for now (the author, 2026-12-06: "Remove the icon for the mod entirely, for now we'll rely
        /// only on F10"): neither the HUD button nor Unified UI's. The code is kept; true brings both back
        /// (and the options page's "Show button in Unified UI" row, kept hidden in SettingsCatalog.BuildHidden).
        /// </summary>
        internal static readonly bool ButtonShown = false;

        private void BuildButton()
        {
            UUIIntegration.Unregister();
            DestroyHudButton();

            if (!ButtonShown)
            {
                Log.Msg("panel button: none (F10 opens the panel)");
                return;
            }

            bool wanted = Settings.UseUnifiedUI != null && Settings.UseUnifiedUI.value;
            bool registered = wanted && UUIIntegration.Register(IconLoader.Load(), OnUUIToggled);

            if (registered && _panel != null)
                UUIIntegration.SetPressed(_panel.isVisible);

            if (!registered)
                CreateHudButton();

            Log.Msg("panel button: " + (registered ? "Unified UI" : "HUD button") + " (Unified UI wanted=" + wanted + ")");
        }

        private void CreateHudButton()
        {
            _hudButton = UIView.GetAView().AddUIComponent(typeof(ModButton)) as ModButton;
            if (_hudButton == null)
                return;

            _hudButton.OnClicked = () => SetPanelVisible(_panel == null || !_panel.isVisible);
        }

        /// <summary>Puts the HUD button where the settings say, after a Reset or a hand edit of LightAndShade.xml.</summary>
        public static void PlaceHudButton()
        {
            if (Instance != null && Instance._hudButton != null)
                Instance._hudButton.Place();
        }

        private void DestroyHudButton()
        {
            if (_hudButton == null)
                return;

            Destroy(_hudButton.gameObject);
            _hudButton = null;
        }

        private void OnPanelVisibilityChanged(UIComponent component, bool visible)
        {
            UUIIntegration.SetPressed(visible);
        }

        private void OnUUIToggled(bool active)
        {
            Log.Msg("panel: Unified UI toggled it " + (active ? "on" : "off"));
            SetPanelVisible(active);
        }

        public void SetPanelVisible(bool visible)
        {
            if (_panel == null)
                return;

            if (visible)
            {
                _panel.Show();
                _panel.BringToFront();
            }
            else
            {
                _panel.Hide();
            }
        }

        private void OnLocaleChanged()
        {
            if (Settings.Language != null && Settings.Language.value != 0)
                return; // a language chosen on the options page does not follow the game's

            Log.Msg("localization: the game's language changed to '" + Localization.CurrentCode + "'; rebuilding the panel");
            CreatePanel();
        }

        private void OnDestroy()
        {
            LocaleManager.eventLocaleChanged -= OnLocaleChanged;
            UUIIntegration.Unregister();
            DestroyHudButton();

            if (_panel != null)
            {
                Destroy(_panel.gameObject);
                _panel = null;
            }

            if (Instance == this)
                Instance = null;
        }
    }
}
