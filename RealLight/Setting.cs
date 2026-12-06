using System.Collections.Generic;

namespace RealLight
{
    /// <summary>
    /// One saved setting: a value held in memory and written to LightAndShade.xml by
    /// <see cref="SettingsXml"/>. The lower-case <c>value</c> and <c>name</c> are those of the
    /// game's SavedFloat / SavedBool / SavedInt, which these stand in for (Real Glass's types,
    /// with this mod's file).
    /// </summary>
    /// <remarks>
    /// Like a Saved*, a setting does not remember its default: the constructor's value is only
    /// what it holds until the file is read. <see cref="Settings.Defaults"/> and the catalog are
    /// what can put a default back.
    ///
    /// A value is read from any thread and written on the main thread only -- by the UIs, a
    /// reset, or a reload of the file. A plain field is all that needs.
    /// </remarks>
    public abstract class Setting
    {
        private static readonly List<Setting> Registry = new List<Setting>();

        protected Setting(string name)
        {
            this.name = name;
            Registry.Add(this);
        }

        /// <summary>The element name in LightAndShade.xml. Permanent once released.</summary>
        public string name { get; private set; }

        /// <summary>Every setting ever constructed, so the file can say which one has no catalog row.</summary>
        public static IList<Setting> All
        {
            get { return Registry; }
        }

        protected void Changed()
        {
            SettingsXml.MarkDirty();
        }
    }

    public sealed class FloatSetting : Setting
    {
        private float _value;

        public FloatSetting(string name, float value)
            : base(name)
        {
            _value = value;
        }

        public float value
        {
            get { return _value; }
            set
            {
                if (_value.Equals(value))
                    return;

                _value = value;
                Changed();
            }
        }
    }

    public sealed class BoolSetting : Setting
    {
        private bool _value;

        public BoolSetting(string name, bool value)
            : base(name)
        {
            _value = value;
        }

        public bool value
        {
            get { return _value; }
            set
            {
                if (_value == value)
                    return;

                _value = value;
                Changed();
            }
        }
    }

    /// <summary>A name (a LUT's, as the game lists it): kept as written, never null.</summary>
    public sealed class TextSetting : Setting
    {
        private string _value;

        public TextSetting(string name, string value)
            : base(name)
        {
            _value = value ?? string.Empty;
        }

        public string value
        {
            get { return _value; }
            set
            {
                string text = value ?? string.Empty;
                if (_value == text)
                    return;

                _value = text;
                Changed();
            }
        }
    }

    public sealed class IntSetting : Setting
    {
        private int _value;

        public IntSetting(string name, int value)
            : base(name)
        {
            _value = value;
        }

        public int value
        {
            get { return _value; }
            set
            {
                if (_value == value)
                    return;

                _value = value;
                Changed();
            }
        }
    }
}
