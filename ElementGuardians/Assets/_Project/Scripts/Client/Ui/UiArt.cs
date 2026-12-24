using TMPro;
using UnityEngine;

namespace EG.Client.Ui
{
    /// The UI's art (T37) where a build finds it: Resources/UiArt points at the fonts, the 9-sliced frames and the icons
    /// under Art/. EG/Import UI (UiImport) fills it; UiKit.Art reads it.
    public sealed class UiArt : ScriptableObject
    {
        public const string Resource = "UiArt";

        public TMP_FontAsset Heading, Body, Bold;
        public Sprite Panel, Button, Tab, TabOn, Track, Fill, Handle, Focus;
        public Sprite[] Icons = new Sprite[0];
        public Sprite[] Parts = new Sprite[0];   // T90: every frame, by its file name (the HUD's slots and keycaps, the logo's rule)
        public Material Logo;                     // T90: the heading font with a soft shadow under it
        public Sprite[] Pictures = new Sprite[0]; // T109: pictures by their file name (the level select's biomes)

        /// An icon by its file name (`element_fire`), or null.
        public Sprite Icon(string name) => Find(Icons, name);

        /// A frame by its file name (`slot`), or null.
        public Sprite Part(string name) => Find(Parts, name);

        /// A picture by its file name (`biome_highland`), or null.
        public Sprite Picture(string name) => Find(Pictures, name);

        static Sprite Find(Sprite[] set, string name)
        {
            foreach (var s in set) if (s != null && s.name == name) return s;
            return null;
        }
    }
}
