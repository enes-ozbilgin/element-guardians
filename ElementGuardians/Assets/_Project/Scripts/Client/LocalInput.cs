using EG.Core;
using EG.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using Act = EG.Client.Controls.Act;

namespace EG.Client
{
    /// Keyboard + mouse for a human player. Presses are sampled every render frame and folded into counters,
    /// so a click between two network ticks is never lost.
    public sealed class LocalInput : IIntentSource
    {
        readonly Camera _camera;
        readonly GameSettings _prefs;   // the keys (T42)
        byte _castPresses, _dashPresses, _weaponSlot;
        ushort _held;
        public Vector2 AimPoint { get; private set; }
        public bool Enabled = true;

        public LocalInput(Camera camera, GameSettings prefs) { _camera = camera; _prefs = prefs; }

        public enum Use { Market, Chest, Spell }

        /// What the Interact key does (T52, SPEC-v3 §8.1): the market's window at its counter (GameUi opens it), else a shut
        /// chest within reach, else the spell on the key it shares (E).
        public static Use Interact(bool market, bool chest) => market ? Use.Market : chest ? Use.Chest : Use.Spell;

        /// Called every frame by ClientApp.
        public void Poll(PlayerAvatar self, MatchServer match)
        {
            var mouse = Mouse.current; var kb = Keyboard.current;
            if (mouse == null || kb == null || self == null || match == null) return;
            AimPoint = MouseOnPlane(mouse.position.ReadValue());
            if (!Enabled) { _held = 0; return; }

            var view = self.Character.Value;
            var c = _prefs.Controls;
            PollWeaponSlot(c, mouse, new[] { view.Weapon0, view.Weapon1, view.Weapon2 });
            if (c.Pressed(Act.HealthPotion)) self.CmdUseItem((byte)ItemKind.HealthPotion);
            if (c.Pressed(Act.ManaPotion)) self.CmdUseItem((byte)ItemKind.ManaPotion);
            // Mouse spells follow the weapon the server says is in hand, so a switch in flight never sends an unowned spell.
            var (left, right) = match.Content.MouseSpells(self.Weapon.Value, (Element)self.Element.Value);
            // Interact (E): the market's window at its counter, a shut chest within reach (SPEC-v2 §13.4), else the spell on E.
            if (c.Pressed(Act.Interact))
            {
                var app = ClientApp.Instance;
                var chest = app != null ? app.World.Props.NearestClosed(self.transform.position, CombatSim.ChestReach) : null;
                var use = Interact(app != null && app.Ui.MarketReady, chest != null);
                if (use == Use.Market) return;   // GameUi opens the window on this press
                if (use == Use.Chest) { self.CmdOpenChest(chest.Key); return; }
            }
            // E/R: the spell slots, cast like a mouse spell (a new press on the key's own spell).
            if (view.SpellE != 0 && c.Pressed(Act.SpellE)) { _held = view.SpellE; _castPresses++; return; }
            if (view.SpellR != 0 && c.Pressed(Act.SpellR)) { _held = view.SpellR; _castPresses++; return; }
            if ((_held == view.SpellE && view.SpellE != 0 && c.Held(Act.SpellE)) || (_held == view.SpellR && view.SpellR != 0 && c.Held(Act.SpellR))) return;
            if (left == 0) return;
            // A click on a panel (stat screen) is a button press, not a spell; a spell already held keeps going.
            bool clickForUi = _held == 0 && UnityEngine.EventSystems.EventSystem.current?.IsPointerOverGameObject() == true;
            if (!clickForUi)
            {
                if (mouse.leftButton.wasPressedThisFrame) { _held = left; _castPresses++; }
                else if (mouse.rightButton.wasPressedThisFrame) { _held = right; _castPresses++; }
                if (!mouse.leftButton.isPressed && !mouse.rightButton.isPressed) _held = 0;
                else if (_held != left && _held != right) _held = mouse.leftButton.isPressed ? left : right;
            }
            if (c.Pressed(Act.Dash)) _dashPresses++;
        }

        /// 1/2/3 pick a slot; the wheel steps to the next filled slot.
        void PollWeaponSlot(Controls c, Mouse mouse, ushort[] loadout)
        {
            if (c.Pressed(Act.Weapon1)) _weaponSlot = 0;
            else if (c.Pressed(Act.Weapon2)) _weaponSlot = 1;
            else if (c.Pressed(Act.Weapon3)) _weaponSlot = 2;
            float wheel = mouse.scroll.ReadValue().y;
            if (wheel == 0f || loadout.Length == 0) return;
            int step = wheel < 0f ? 1 : loadout.Length - 1;
            for (int i = 1; i <= loadout.Length; i++)
            {
                int next = (_weaponSlot + step * i) % loadout.Length;
                if (loadout[next] != 0) { _weaponSlot = (byte)next; return; }
            }
        }

        public void Fill(ref NetIntent intent, PlayerAvatar self, MatchServer match)
        {
            var c = _prefs.Controls;
            Vector2 move = Vector2.zero;
            if (Enabled)
            {
                if (c.Held(Act.Up)) move.y += 1; if (c.Held(Act.Down)) move.y -= 1;
                if (c.Held(Act.Right)) move.x += 1; if (c.Held(Act.Left)) move.x -= 1;
            }
            intent.Move = move.sqrMagnitude > 1f ? move.normalized : move;
            intent.Aim = AimPoint;
            intent.HeldSpell = _held;
            intent.CastPresses = _castPresses;
            intent.DashPresses = _dashPresses;
            intent.WeaponSlot = _weaponSlot;
        }

        Vector2 MouseOnPlane(Vector2 screen)
        {
            var ray = _camera.ScreenPointToRay(screen);
            return Geo.RayToPlane(new System.Numerics.Vector3(ray.origin.x, ray.origin.y, ray.origin.z),
                new System.Numerics.Vector3(ray.direction.x, ray.direction.y, ray.direction.z), 0f, out var hit)
                ? new Vector2(hit.X, hit.Y) : AimPoint;
        }
    }
}
