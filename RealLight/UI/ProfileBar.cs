using System;
using System.Collections.Generic;
using ColossalFramework.UI;
using ModsLibCS1.UI;
using UnityEngine;

namespace RealLight.UI
{
    /// <summary>
    /// The Presets tab's profile bar (0.1.2): Volumetric Weather's ProfileBar, in one row of the tab:
    ///   Profile   [ Natural        v ]  [Save] [Revert] [+] [-]
    ///             a short message (Unsaved changes, Saved., why a name cannot be used)
    /// </summary>
    /// <remarks>
    /// The list: "(unsaved profile)" (only while none is picked), the built-in profiles Natural and Cinematic (the
    /// looks), then every file in "LightAndShade presets". Picking asks nothing unless the settings have changes kept
    /// nowhere, which the pick would throw away: then it asks first (Profiles.Confirm.*). Save is lit only while there
    /// is something to save; on "(unsaved profile)" or a built-in profile it opens the name field as "+" does (they
    /// have no file to save into). Revert puts the picked profile back (asks nothing: throwing the changes away is all
    /// it does). "+" swaps the list for a name field: Enter or a click elsewhere saves, Escape cancels, a name that
    /// cannot be used turns red and the message says why. "-" asks, then deletes the picked profile's file (never a
    /// built-in one). Every rule as in Volumetric Weather, so the two mods' bars work alike.
    ///
    /// The folder is listed when the bar is built, just before the list opens, and after anything that adds or removes
    /// a file -- never while the list is open: setting a dropdown's items closes it.
    /// </remarks>
    internal sealed class ProfileBar
    {
        private const float ControlHeight = 26f;
        private const float ButtonWidth = 28f;
        private const int VisibleItems = 10;
        /// <summary>The most of a name the list shows: as many as its width holds (set when built), 34 at most.</summary>
        private int _shownCharacters = 34;
        private const float MessageShownFor = 4f;
        private const float InvalidShownFor = 1.5f;

        /// <summary>The list's "(unsaved profile)" entry: no name a file can have.</summary>
        private const string UnsavedEntry = "\u0001unsaved";

        private readonly Builder _ui;
        private readonly List<string> _entries = new List<string>();
        private readonly UIDropDown _drop;
        private readonly UIButton _cycle;
        private readonly UITextField _field;
        private readonly UIButton _save, _revert, _add, _remove;
        private readonly UILabel _message;

        private UIListBox _popup;
        private bool _refreshing;
        private bool _resync;
        private bool _naming;
        private bool _saveLit;
        private float _messageUntil = -1f;
        private float _invalidUntil = -1f;
        private string _lasting;
        private bool _refreshFailed;
        private static bool _loggedFallback;

        /// <summary>
        /// Builds the bar from <paramref name="left"/> to <paramref name="right"/> in the row at <paramref name="y"/>, its
        /// message under it at <paramref name="messageY"/>. Every component goes into <paramref name="parts"/>.
        /// </summary>
        public ProfileBar(Builder ui, UIComponent page, float left, float right, float y, float messageY, List<UIComponent> parts)
        {
            _ui = ui;
            float top = y + 4f;
            float gap = 4f;

            // From the right: [-] [+] [Revert] [Save].
            float x = right - ButtonWidth;
            _remove = Button(page, "-", ButtonWidth, x, top, parts);
            _remove.textScale = 1.1f;
            _remove.eventClick += (component, e) => ConfirmRemove();

            x -= gap + ButtonWidth;
            _add = Button(page, "+", ButtonWidth, x, top, parts);
            _add.textScale = 1.1f;
            _add.eventClick += (component, e) => StartNaming();

            float revertWidth = Fit(Localization.Get("Profiles.Revert"));
            x -= gap + revertWidth;
            _revert = Button(page, Localization.Get("Profiles.Revert"), revertWidth, x, top, parts);
            _revert.eventClick += (component, e) => RevertClicked();

            float saveWidth = Fit(Localization.Get("Profiles.Save"));
            x -= gap + saveWidth;
            _save = Button(page, Localization.Get("Profiles.Save"), saveWidth, x, top, parts);
            _save.eventClick += (component, e) => SaveClicked();

            Vector2 size = new Vector2(Mathf.Max(80f, x - ui.Theme.Gap - left), ControlHeight);
            _shownCharacters = Mathf.Clamp((int)((size.x - 34f) / 7f), 12, 34);
            Vector3 at = new Vector3(left, top);

            string missing;
            _drop = _ui.AddDropDown(page, size, at, VisibleItems, out missing);
            if (_drop != null)
            {
                parts.Add(_drop);
                _drop.eventSelectedIndexChanged += (component, index) =>
                {
                    if (!_refreshing)
                        Picked(index);
                };

                // Just before the list opens: its click comes after this press.
                _drop.triggerButton.eventMouseDown += (component, e) =>
                {
                    if (!ListOpen)
                        Relist();
                };

                _drop.eventDropdownOpen += (UIDropDown dropdown, UIListBox popup, ref bool overridden) => _popup = popup;
                _drop.eventDropdownClose += (UIDropDown dropdown, UIListBox popup, ref bool overridden) => _popup = null;
            }
            else
            {
                _cycle = Button(page, string.Empty, size.x, left, top, parts);
                _cycle.eventClick += (component, e) => Cycle();

                if (!_loggedFallback)
                {
                    _loggedFallback = true;
                    Log.Warn("profile bar: the atlas has no '" + missing + "', so the profile list is a button that moves to the next profile on each click");
                }
            }

            _field = _ui.AddTextField(page, size, at, ProfileName.MaxLength);
            _field.isVisible = false;
            _field.eventTextSubmitted += (component, text) => Submitted(text);
            _field.eventTextCancelled += (component, text) => StopNaming(null);
            parts.Add(_field);

            _message = _ui.AddLabel(page, string.Empty, new Vector3(left, messageY), _ui.Theme.NoteScale);
            _message.autoSize = false;
            _message.wordWrap = true;
            _message.verticalAlignment = UIVerticalAlignment.Top;
            _message.size = new Vector2(Mathf.Max(40f, right - left), 28f);
            parts.Add(_message);

            Relist();
            Refresh();
        }

        private float Fit(string text)
        {
            return Mathf.Max(50f, Mathf.Ceil(_ui.Measure(_ui.Caps(text), _ui.Theme.TextScale)) + (_ui.Theme.Caps ? text.Length : 0) + 18f);
        }

        private UIButton Button(UIComponent page, string text, float width, float x, float top, List<UIComponent> parts)
        {
            UIButton button = _ui.AddButton(page, text, new Vector2(width, ControlHeight), new Vector3(x, top));
            button.canFocus = false;
            parts.Add(button);
            return button;
        }

        /// <summary>From the panel's refresh, four times a second: the pick, the buttons, the message.</summary>
        public void Refresh()
        {
            try
            {
                RefreshNow();
            }
            catch (Exception e)
            {
                if (!_refreshFailed)
                {
                    _refreshFailed = true;
                    Log.Error("profile bar: refreshing failed", e);
                }
            }
        }

        private bool ListOpen
        {
            get { return _popup != null; }
        }

        private void RefreshNow()
        {
            int index = ShownIndex();

            // Picked some other way -- a reset, a file gone -- or new since the list was read; or a pick that did not
            // work or waits for an answer, which shows the one in force meanwhile.
            if ((index < 0 || _resync) && !ListOpen)
            {
                _resync = false;
                Relist();
                index = ShownIndex();
            }

            if (index >= 0 && !ListOpen)
                ShowPick(index);

            bool unsaved = Profiles.HasUnsavedChanges;
            RefreshButtons(unsaved);

            float now = Time.realtimeSinceStartup;
            if (_invalidUntil >= 0f && now > _invalidUntil)
            {
                _invalidUntil = -1f;
                _field.textColor = _ui.Theme.FieldText;
            }

            if (_messageUntil >= 0f && now > _messageUntil)
            {
                _messageUntil = -1f;
                _message.text = string.Empty;
                _lasting = null;
            }

            if (_messageUntil < 0f && !_naming)
            {
                string lasting = Profiles.State == Profiles.Status.Unreadable ? Localization.Get("Profiles.Unreadable")
                    : unsaved ? Localization.Get("Profiles.Unsaved")
                    : string.Empty;

                if (lasting != _lasting)
                {
                    _lasting = lasting;
                    _message.textColor = _ui.Theme.Warning;
                    _message.text = lasting;
                }
            }
        }

        private void RefreshButtons(bool unsaved)
        {
            bool lit = !_naming && unsaved;
            if (lit != _saveLit)
            {
                _saveLit = lit;
                _ui.SetAccent(_save, lit);
            }

            _save.isEnabled = !_naming && unsaved;
            _revert.isEnabled = !_naming && unsaved && Profiles.State == Profiles.Status.Selected;
            _add.isEnabled = !_naming;
            _remove.isEnabled = !_naming && Profiles.Selected.Length > 0 && !Profiles.BuiltInPicked;
        }

        // ---- the list --------------------------------------------------------------------------

        private void Relist()
        {
            _entries.Clear();
            if (Profiles.Selected.Length == 0)
                _entries.Add(UnsavedEntry);
            _entries.Add(Profiles.NaturalId);
            _entries.Add(Profiles.CinematicId);
            _entries.AddRange(Profiles.List());

            // A pick the folder does not list (its file went a moment ago) stays in view until it is let go.
            string picked = Profiles.Selected;
            if (picked.Length > 0 && IndexOf(picked) < 0)
                _entries.Add(picked);

            if (_drop != null)
            {
                var shown = new string[_entries.Count];
                for (int i = 0; i < shown.Length; i++)
                    shown[i] = EntryText(i);

                _refreshing = true;
                try
                {
                    _drop.items = shown;
                }
                finally
                {
                    _refreshing = false;
                }
            }

            ShowPick(Mathf.Max(0, ShownIndex()));
        }

        private int ShownIndex()
        {
            string picked = Profiles.Selected;
            if (picked.Length == 0)
                return _entries.IndexOf(UnsavedEntry);

            return IndexOf(picked);
        }

        private string EntryText(int index)
        {
            if (_entries[index] == UnsavedEntry)
                return Localization.Get("Profiles.UnsavedProfile");

            if (Profiles.IsBuiltIn(_entries[index]))
                return Profiles.Shown(_entries[index]);

            return Shorten(_entries[index]);
        }

        private void ShowPick(int index)
        {
            if (_drop != null)
            {
                if (_drop.selectedIndex == index)
                    return;

                _refreshing = true;
                try
                {
                    _drop.selectedIndex = index;
                }
                finally
                {
                    _refreshing = false;
                }
            }
            else if (_cycle != null && index >= 0 && index < _entries.Count)
            {
                string text = EntryText(index);
                if (_cycle.text != text)
                    _cycle.text = text;
            }
        }

        private int IndexOf(string name)
        {
            if (string.IsNullOrEmpty(name))
                return -1;

            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i] != UnsavedEntry && ProfileName.Same(_entries[i], name))
                    return i;
            }

            return -1;
        }

        /// <summary>Never half a character: a cut through an emoji would stop the game drawing any new text (TextCut).</summary>
        private string Shorten(string name)
        {
            string whole = TextCut.Whole(name);
            return whole.Length <= _shownCharacters ? whole : TextCut.First(whole, _shownCharacters - 3) + "...";
        }

        /// <summary>An entry was picked in the list.</summary>
        private void Picked(int index)
        {
            try
            {
                if (index < 0 || index >= _entries.Count)
                    return;

                string name = _entries[index];
                string picked = Profiles.Selected;

                // "(unsaved profile)" is what the settings are, not something to pick: nothing changes.
                if (name == UnsavedEntry || (ProfileName.Same(name, picked) && Profiles.State == Profiles.Status.Selected))
                {
                    _resync = true;
                    return;
                }

                // The list shows the pick in force again at the next refresh -- not here: this runs inside the list's
                // own click, and re-listing closes it.
                _resync = true;

                if (Profiles.HasUnsavedChanges)
                {
                    AskBeforePicking(name, picked);
                    return;
                }

                PickNow(name);
            }
            catch (Exception e)
            {
                Log.Error("profile bar: picking an entry failed", e);
                _resync = true;
            }
        }

        private void AskBeforePicking(string name, string picked)
        {
            string shown = Profiles.Shown(name);
            string question = picked.Length > 0
                ? Localization.Get("Profiles.Confirm.Discard", Profiles.Shown(picked), shown)
                : Localization.Get("Profiles.Confirm.Replace", shown);

            try
            {
                ConfirmPanel.ShowModal(Mod.DisplayName, question, (component, result) =>
                {
                    if (result != 1)
                    {
                        Log.Msg("profile: picking '" + name + "' cancelled; the settings keep their changes");
                        return;
                    }

                    try
                    {
                        PickNow(name);
                    }
                    catch (Exception e)
                    {
                        Log.Error("profile bar: picking '" + name + "' failed", e);
                    }
                });
            }
            catch (Exception e)
            {
                // Nothing is thrown away without an answer.
                Log.Error("Could not ask before picking the profile, so it was not picked.", e);
            }
        }

        private void PickNow(string name)
        {
            if (!Profiles.Select(name))
                Say(Localization.Get(Profiles.IsBuiltIn(name) ? "Profiles.Failed" : "Profiles.Unreadable"), _ui.Theme.Warning);

            _resync = true;
        }

        /// <summary>The stand-in for the dropdown: each click picks the next entry.</summary>
        private void Cycle()
        {
            Relist();
            if (_entries.Count < 2)
                return;

            int next = (Mathf.Max(0, ShownIndex()) + 1) % _entries.Count;
            Picked(next);
            Relist();
        }

        // ---- Save, Revert ----------------------------------------------------------------------

        private void SaveClicked()
        {
            if (_naming)
                return;

            // "(unsaved profile)", or a built-in profile with changes (no file): a new profile, named first, as "+" does.
            if (Profiles.Selected.Length == 0 || Profiles.BuiltInPicked)
            {
                StartNaming();
                return;
            }

            try
            {
                if (Profiles.SaveSelected())
                    Say(Localization.Get("Profiles.Saved"), _ui.Theme.Status);
                else
                    Say(Localization.Get("Profiles.Failed"), _ui.Theme.Warning);

                RefreshButtons(Profiles.HasUnsavedChanges);
            }
            catch (Exception e)
            {
                Log.Error("profile bar: saving the profile failed", e);
            }
        }

        private void RevertClicked()
        {
            if (_naming || Profiles.Selected.Length == 0)
                return;

            try
            {
                if (Profiles.Revert())
                    Say(Localization.Get("Profiles.Reverted"), _ui.Theme.Status);
                else
                    Say(Localization.Get("Profiles.Unreadable"), _ui.Theme.Warning);

                _resync = true;
                RefreshButtons(Profiles.HasUnsavedChanges);
            }
            catch (Exception e)
            {
                Log.Error("profile bar: reverting the profile failed", e);
            }
        }

        // ---- + ---------------------------------------------------------------------------------

        private void StartNaming()
        {
            if (_naming)
                return;

            try
            {
                _naming = true;
                if (_drop != null)
                    _drop.Hide();
                else
                    _cycle.Hide();

                RefreshButtons(false);

                _field.text = ProfileName.NextFree(Profiles.List(), Localization.Get("Profiles.NewName"));
                _field.textColor = _ui.Theme.FieldText;
                _invalidUntil = -1f;
                _field.Show();
                _field.Focus(); // selects the whole name (selectOnFocus): typing replaces it

                Say(Localization.Get("Profiles.Naming"), _ui.Theme.Status, 0f);
            }
            catch (Exception e)
            {
                Log.Error("profile bar: could not open the name field", e);
                StopNaming(null);
            }
        }

        private void Submitted(string text)
        {
            if (!_naming)
                return;

            // Enter, or a click somewhere else: the field has lost its focus either way by now.
            bool byEnter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);

            try
            {
                string error;
                if (Profiles.Add(text, out error))
                {
                    StopNaming(Localization.Get("Profiles.Added"));
                    Relist();
                    SettingsCatalog.RefreshAllUIs();
                    return;
                }

                if (byEnter)
                {
                    // It stays open, in red, with the reason beside it: fix the name, or Escape.
                    _field.textColor = _ui.Theme.Invalid;
                    _invalidUntil = Time.realtimeSinceStartup + InvalidShownFor;
                    Say(error, _ui.Theme.Warning, 0f);
                    _field.Focus();
                    return;
                }

                StopNaming(null);
                Say(error, _ui.Theme.Warning);
            }
            catch (Exception e)
            {
                Log.Error("profile bar: making a profile failed", e);
                StopNaming(null);
            }
        }

        private void StopNaming(string message)
        {
            _naming = false;
            _invalidUntil = -1f;
            _field.Hide();

            if (_drop != null)
                _drop.Show();
            else if (_cycle != null)
                _cycle.Show();

            RefreshButtons(Profiles.HasUnsavedChanges);
            Say(message ?? string.Empty, _ui.Theme.Status);
        }

        // ---- - ---------------------------------------------------------------------------------

        private void ConfirmRemove()
        {
            string name = Profiles.Selected;
            if (name.Length == 0 || _naming || Profiles.BuiltInPicked)
                return;

            try
            {
                ConfirmPanel.ShowModal(Mod.DisplayName, Localization.Get("Profiles.Confirm.Remove", name), (component, result) =>
                {
                    if (result != 1)
                    {
                        Log.Msg("profile: removing '" + name + "' cancelled");
                        return;
                    }

                    try
                    {
                        if (!Profiles.Remove(name))
                            Say(Localization.Get("Profiles.Failed"), _ui.Theme.Warning);

                        Relist();
                        SettingsCatalog.RefreshAllUIs();
                    }
                    catch (Exception e)
                    {
                        Log.Error("profile bar: removing '" + name + "' failed", e);
                    }
                });
            }
            catch (Exception e)
            {
                // Nothing is deleted without an answer.
                Log.Error("Could not ask about removing the profile, so nothing was removed.", e);
            }
        }

        // ---- the message ---------------------------------------------------------------------------

        /// <summary>A short line under the bar: gone after a few seconds, or with 0, when something replaces it.</summary>
        private void Say(string text, Color32 colour, float seconds = MessageShownFor)
        {
            _message.textColor = colour;
            _message.text = text ?? string.Empty;
            _lasting = null;
            _messageUntil = string.IsNullOrEmpty(text) ? -1f
                : seconds > 0f ? Time.realtimeSinceStartup + seconds
                : float.MaxValue;
        }
    }
}
