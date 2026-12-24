using System;
using System.Collections.Generic;
using System.Linq;
using EG.Client.Ui;
using UnityEngine.InputSystem;

namespace EG.Client
{
    /// The keyboard keys of the game's actions (T42), as GameSettings keeps them (`Keys`, saved in settings.json). The
    /// mouse buttons (spells, the weapon wheel) and F12 stay as they are. LocalInput, the stat screen and the game menu
    /// read the actions, never a key. Interact may share a spell slot's key: next to a chest the chest comes first.
    public sealed class Controls
    {
        public enum Act { Up, Down, Left, Right, Dash, Interact, SpellE, SpellR, Weapon1, Weapon2, Weapon3, HealthPotion, ManaPotion, Stats, Inventory, Pause }

        /// The keys the game always had.
        static readonly Key[] DefaultKeys =
        {
            Key.W, Key.S, Key.A, Key.D, Key.Space, Key.E, Key.E, Key.R, Key.Digit1, Key.Digit2, Key.Digit3, Key.F, Key.G, Key.Tab, Key.I, Key.Escape,
        };

        readonly Key[] _keys;
        Controls(Key[] keys) => _keys = keys;

        public Key this[Act act] => _keys[(int)act];

        public bool Pressed(Act act) => Keyboard.current?[_keys[(int)act]].wasPressedThisFrame == true;
        public bool Held(Act act) => Keyboard.current?[_keys[(int)act]].isPressed == true;

        public static GameSettings.Binding[] Defaults() => Bindings(DefaultKeys);

        /// The keys of `bindings`; an action that is missing or cannot be read (an unknown key) keeps its default, and an
        /// unknown action is dropped.
        public static Controls From(GameSettings.Binding[] bindings)
        {
            var keys = (Key[])DefaultKeys.Clone();
            foreach (var b in bindings ?? new GameSettings.Binding[0])
                if (Enum.TryParse(b.Action, out Act act) && Enum.IsDefined(typeof(Act), act)
                    && Enum.TryParse(b.Key, out Key key) && key != Key.None && Enum.IsDefined(typeof(Key), key))
                    keys[(int)act] = key;
            return new Controls(keys);
        }

        /// The same keys with `act` on `key`, as bindings to keep.
        public GameSettings.Binding[] With(Act act, Key key)
        {
            var keys = (Key[])_keys.Clone();
            keys[(int)act] = key;
            return Bindings(keys);
        }

        public GameSettings.Binding[] Bindings() => Bindings(_keys);

        static GameSettings.Binding[] Bindings(Key[] keys) =>
            keys.Select((k, i) => new GameSettings.Binding { Action = ((Act)i).ToString(), Key = k.ToString() }).ToArray();

        /// The pairs of actions on one key that get in each other's way (the interact key on a spell slot's does not).
        public List<(Act, Act)> Conflicts()
        {
            var found = new List<(Act, Act)>();
            for (int a = 0; a < _keys.Length; a++)
                for (int b = a + 1; b < _keys.Length; b++)
                    if (_keys[a] == _keys[b] && !Shared((Act)a, (Act)b)) found.Add(((Act)a, (Act)b));
            return found;
        }

        static bool Shared(Act a, Act b) => a == Act.Interact && b is Act.SpellE or Act.SpellR;

        /// A key as the settings screen writes it.
        public static string Name(Key key) => key switch
        {
            >= Key.Digit1 and <= Key.Digit0 => key.ToString().Substring(5),
            Key.Space => Strings.T("key.space"),
            Key.Escape => "Esc",
            Key.UpArrow => Strings.T("key.up"),
            Key.DownArrow => Strings.T("key.down"),
            Key.LeftArrow => Strings.T("key.left"),
            Key.RightArrow => Strings.T("key.right"),
            _ => key.ToString(),
        };
    }
}
