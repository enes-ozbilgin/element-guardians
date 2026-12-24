using System.Collections.Generic;
using System.Linq;
using EG.Core;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using EG.Client.Ui;

namespace EG.Client
{
    /// What the market panel can say before and after the server answers. The server's Shop.Buy is the authority;
    /// these only grey out rows the client can already see are out of reach and word the server's reply.
    public static class ShopHints
    {
        public enum Kind { Weapon, Spell, Potion, Revive, Talisman }

        public static Kind Category(Content c, ushort id) =>
            c.Talisman(id) != null ? Kind.Talisman : c.Weapon(id) != null ? Kind.Weapon : c.Spell(id) != null || c.SpellSet(id) != null ? Kind.Spell : c.Item(id)?.Kind == ItemKind.Phoenix ? Kind.Revive : Kind.Potion;

        public static Reject Hint(Content c, CharacterView v, Element element, ShopEntry entry)
        {
            ushort id = entry.Id;
            if (c.SpellSet(id) is { } set) id = set.SpellFor(c, element);   // a set sells the buyer's own version
            var item = c.Item(id);
            if (c.Talisman(id) != null) { if (v.Talisman == id) return Reject.AlreadyOwned; }
            else if (item != null)
            {
                int have = item.Kind switch { ItemKind.HealthPotion => v.HealthPotions, ItemKind.ManaPotion => v.ManaPotions, _ => v.Phoenix };
                if (have >= item.StackLimit) return Reject.StackFull;
            }
            else if (c.Weapon(id) != null) { if (v.Weapon0 == id || v.Weapon1 == id || v.Weapon2 == id) return Reject.AlreadyOwned; }
            else if (c.Spell(id) is { } s)
            {
                if (s.Element != element) return Reject.WrongElement;
                if (v.SpellE == id || v.SpellR == id) return Reject.AlreadyOwned;
            }
            return v.Gold < entry.Price ? Reject.NoGold : Reject.None;
        }

        public static string Message(Reject r) => r switch
        {
            Reject.None => Strings.T("shop.bought"),
            Reject.NotForSale => Strings.T("shop.not_for_sale"),
            Reject.TooFar => Strings.T("shop.too_far"),
            Reject.EnemiesNear => Strings.T("shop.enemies_near"),
            Reject.NoGold => Strings.T("shop.no_gold"),
            Reject.StackFull => Strings.T("shop.stack_full"),
            Reject.AlreadyOwned => Strings.T("shop.owned"),
            Reject.WrongElement => Strings.T("shop.wrong_element"),
            Reject.Dead => Strings.T("shop.dead"),
            Reject.WrongState => Strings.T("shop.wrong_state"),
            _ => r.ToString(),
        };

        /// A talisman's bonus alone, e.g. "Ateş direnci +%15" (T52: the market's effect line).
        public static string TalismanBonus(TalismanDef t)
        {
            var parts = new List<string>();
            if (t.Speed > 0f) parts.Add(Strings.T("talisman.speed", t.Speed * 100f));
            if (t.Spell > 0f) parts.Add(Strings.T("talisman.spell", t.Spell * 100f));
            if (t.MaxHp > 0) parts.Add(Strings.T("talisman.hp", t.MaxHp));
            if (t.ResistCut > 0f) parts.Add(Strings.T("talisman.resist", Strings.Element(t.Resist), t.ResistCut * 100f));
            return string.Join(", ", parts);
        }

    }

    /// The market as the client dresses it (T51, SPEC-v3 §8.1). A level's market house comes with its biome scene (LevelMap
    /// puts it there, with the server's collision); this puts the reach ring on the altar point, where buying works, and
    /// lights the house's sign. The arena test bed has no house: it shows a small counter with the masked merchant behind it.
    public sealed class MarketView
    {
        static readonly Color Warm = new(1f, 0.72f, 0.4f), Rune = new(1f, 0.78f, 0.35f), Mask = new(0.95f, 0.92f, 0.85f);
        public readonly Transform Root;
        public readonly GameObject Counter;   // the arena test bed's
        public readonly MeshRenderer Ring;

        public MarketView(Transform parent)
        {
            Root = new GameObject("Market").transform;
            Root.SetParent(parent, false);
            Counter = ArenaCounter(Root);
            Ring = Vfx.Ground("Reach", Vfx.Ring, Vfx.Mat("M_DecalAdd"), Root, Shop.AltarReach, 0.03f);
            Vfx.SetColor(Ring, Warm * 0.45f);
        }

        /// At the altar point; `level`: the level's own house stands there, so no counter of the view's own.
        public void Show(System.Numerics.Vector2 altar, bool level)
        {
            Root.position = new Vector3(altar.X, 0f, altar.Y);
            Counter.SetActive(!level);
        }

        /// A warm light in front of a market house's sign, so "MARKET" reads in the dark biomes too.
        public static Light LightSign(Transform market)
        {
            var letters = market.GetComponentsInChildren<Renderer>().Where(r => r.name.StartsWith("Letter_")).ToList();
            var sign = letters.Aggregate(Vector3.zero, (sum, r) => sum + r.bounds.center) / letters.Count;
            var go = new GameObject("SignLight");
            go.transform.SetParent(market, false);
            go.transform.position = sign + new Vector3(0f, 0.3f, -1.2f);
            var light = go.AddComponent<Light>();
            (light.type, light.color, light.range, light.intensity, light.shadows) = (LightType.Point, Warm, 6f, 2.2f, LightShadows.None);
            return light;
        }

        /// The arena's small counter: a carved stone counter, the masked merchant behind it, runes glowing on top.
        static GameObject ArenaCounter(Transform parent)
        {
            var go = new GameObject("Counter");
            go.transform.SetParent(parent, false);
            var stone = new Color(0.5f, 0.48f, 0.52f);
            var mb = new MeshBuilder();
            Shapes.Rock(mb, new Vector3(0f, 0.45f, 0f), new Vector3(0.9f, 0.45f, 0.6f), 71, 0.12f, stone);      // counter
            Shapes.Rock(mb, new Vector3(0f, 0.98f, 0f), new Vector3(1.05f, 0.1f, 0.7f), 72, 0.08f, stone);      // its top
            Shapes.Lathe(mb, new Vector3(0f, 0f, 0.95f), new[]                                                     // the merchant's robe, behind it
            {
                new Vector2(0.55f, 0f), new Vector2(0.5f, 0.6f), new Vector2(0.38f, 1.3f), new Vector2(0.3f, 1.7f), new Vector2(0.22f, 2.05f), new Vector2(0.01f, 2.3f),
            }, 7, new Color(0.3f, 0.26f, 0.32f));
            Shapes.Spawn("Altar", mb.Build("Altar"), Vfx.Mat("M_Stone"), go.transform);
            var glow = new GameObject("Runes"); glow.transform.SetParent(go.transform, false);
            glow.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            Vfx.Glow(glow.transform, Rune, 1.6f, 1.3f);
            var mask = new GameObject("Mask"); mask.transform.SetParent(go.transform, false);
            mask.transform.localPosition = new Vector3(0f, 1.95f, 0.72f);   // the merchant's face, towards the camera
            Vfx.Glow(mask.transform, Mask, 0.55f, 1.6f);
            return go;
        }
    }

    /// The market's window in the game (T52, SPEC-v3 §8.2): only E at the counter opens it (ShopScreen.NextOpen), never
    /// walking up; a row's click sends the purchase, which the server checks (Shop.Buy); its answer shows in the window.
    public sealed partial class GameUi
    {
        ShopScreen _shopScreen;
        bool _shopAsked, _atMarket, _enemiesAtMarket;

        /// E at the counter goes to the market now: within reach, no enemy near, the battle on and the player up. LocalInput
        /// leaves that E to the window (market › chest › spell).
        public bool MarketReady => _atMarket && !_enemiesAtMarket;

        /// The market's window, for a development bot that presses its rows (T54's shop-ui).
        internal ShopScreen ShopWindow => _shopScreen;

        void BuildShop()
        {
            _shopScreen = new ShopScreen(_canvas, _app.World.Content, id => UiIntent("buy", 0, id, own => own.CmdBuy(id)));
            PlayerAvatar.ClientShopResult -= OnShopResult;   // once, whatever the screens built again (a new language)
            PlayerAvatar.ClientShopResult += OnShopResult;
        }

        void OnShopResult(byte reason, ushort id)
        {
            _shopScreen?.Answer((Reject)reason);
            if (reason != (byte)Reject.None) return;
            Sfx.Buy();   // T71
            if (InputSender.Own() is { } own) Vfx.Purchase(own.transform.position + Vector3.up * 1.2f);   // T69
        }

        /// An intent a window sends (a purchase, an equip), logged as the window's (T54): a scenario tells it from a bot's own command.
        static void UiIntent(string cmd, int slot, ushort id, System.Action<PlayerAvatar> send)
        {
            var own = InputSender.Own();
            if (own == null) return;
            if (cmd.StartsWith("equip")) Sfx.Equip();   // T71: the inventory
            EventLog.Begin("ui_intent", NetBootstrap.Manager.TimeManager.Tick).Add("cmd", cmd).Add("slot", slot).Add("id", id).End();
            send(own);
        }

        /// A development bot at the counter opens the window as a player would with E (captures; T54's shop-ui).
        public void AskShop() => _shopAsked = true;

        void UpdateShop(PlayerAvatar self, MatchServer match)
        {
            bool canShop = self != null && match != null && match.MatchState == MatchState.InBattle && self.Alive.Value;
            var at = canShop ? new Vector2(self.transform.position.x, self.transform.position.z) : Vector2.zero;
            _atMarket = canShop && Vector2.Distance(at, new Vector2(_app.World.MarketAltar.X, _app.World.MarketAltar.Y)) <= Shop.AltarReach;
            _enemiesAtMarket = _atMarket && _app.World.NearestEnemy(at, Shop.EnemyClearance + 0.5f) != null;   // the server's rule, near enough for a prompt
            bool interact = _shopAsked || (_app.Prefs.Controls.Pressed(Controls.Act.Interact) && !_pause.IsOpen && !_settings.IsOpen && !_inventory.IsOpen);
            _shopAsked = false;
            bool open = ShopScreen.NextOpen(_shopScreen.IsOpen, interact && Time.frameCount != _shopScreen.ClosedAt, _atMarket, _enemiesAtMarket, canShop);
            if (open && !_shopScreen.IsOpen) _shopScreen.Open(_app.World.MarketShop, self.Character.Value, (Element)self.Element.Value);
            else if (!open) _shopScreen.Close();
            if (open) _shopScreen.Show(self.Character.Value, (Element)self.Element.Value);
        }
    }
}
