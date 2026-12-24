using System.Collections.Generic;
using System.IO;
using System.Linq;
using EG.Client;
using EG.Client.Ui;
using EG.Net;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Tests
{
    /// T48 (AC-U2): the UI audit finds whatever sticks out of the screen and every text that does not fit its box; the
    /// menu screens pass it on the 16:9 canvas (1920x1080 units in every 16:9 window: 1280x720, 1920x1080, 2560x1440)
    /// and on the 16:10 one (1920x1200), in both languages.
    public class UiAuditTests
    {
        Transform _canvas;
        System.Action<UiKit.Cue> _sound;
        string _dataRoot;

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };
            _canvas = UiKit.Root(null, "Audit", 0);
            _dataRoot = Path.Combine(Path.GetTempPath(), "eg-audit-tests-" + System.Guid.NewGuid().ToString("N"));
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Strings.Current = Strings.Lang.Tr;
            Object.DestroyImmediate(_canvas.gameObject);
            if (Directory.Exists(_dataRoot)) Directory.Delete(_dataRoot, true);
        }

        /// A box standing for the screen, in canvas units.
        RectTransform Screen(float height)
        {
            var rt = new GameObject("Screen", typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(_canvas, false);
            rt.sizeDelta = new Vector2(1920f, height);
            return rt;
        }

        /// What the canvas does before a frame is drawn: every layout worked out. A layout group in a box that has none (T53: tabs
        /// in a column) is worked out a pass after the one above it, so a pass for each such level.
        static void Layout(RectTransform root)
        {
            for (int pass = 0; pass < 4; pass++)
                foreach (var rt in root.GetComponentsInChildren<RectTransform>().Where(r => r.GetComponent<ILayoutController>() != null).Reverse())
                    LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
        }

        [Test] public void APanelHalfOffTheScreenIsFound()
        {
            var screen = Screen(1080f);
            var panel = UiKit.Panel(screen, new Vector2(400f, 300f));
            CollectionAssert.IsEmpty(UiAudit.Check(screen));
            panel.anchoredPosition = new Vector2(900f, 0f);   // its right half past the edge
            Assert.AreEqual(1, UiAudit.Check(screen).Count);
        }

        [Test] public void ATextLongerThanItsBoxIsFound()
        {
            var screen = Screen(1080f);
            var t = UiKit.Text(screen, "kısa");
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.rectTransform.sizeDelta = new Vector2(300f, 60f);
            CollectionAssert.IsEmpty(UiAudit.Check(screen));
            t.text = "çok uzun bir satır, kutusuna hiç sığmayan bir satır";
            var found = UiAudit.Check(screen);
            Assert.AreEqual(1, found.Count);
            StringAssert.Contains("çok uzun", found[0], "it says which text");
        }

        [Test] public void WhatAMaskClipsIsNotCountedButTheMaskIs()
        {
            var screen = Screen(1080f);
            var mask = UiKit.Panel(screen, new Vector2(400f, 300f));
            mask.gameObject.AddComponent<RectMask2D>();
            var list = UiKit.Panel(mask, new Vector2(400f, 3000f));   // a long list running far below the screen
            list.anchoredPosition = new Vector2(0f, -1500f);
            CollectionAssert.IsEmpty(UiAudit.Check(screen));
            mask.anchoredPosition = new Vector2(0f, 500f);
            Assert.AreEqual(1, UiAudit.Check(screen).Count, "the mask itself, off the screen");
        }

        /// The check below is no empty pass: on a screen too small for them the same screens are found out.
        [Test] public void TheSettingsOnAScreenTooSmallAreFound()
        {
            var screen = Screen(500f);
            var settings = new SettingsScreen(screen, new GameSettings(), () => { }, () => { }, () => { }, new[] { (1920, 1080) }, (1920, 1080));
            settings.Open(0);
            Layout(screen);
            var found = UiAudit.Check(screen);
            Assert.Greater(found.Count, 3, string.Join("\n", found));
            Assert.IsTrue(found.Any(f => f.Contains(Strings.Upper(Strings.T("set.close")))), "the Close button below the screen");
        }

        [TestCase(1080f, Strings.Lang.Tr)] [TestCase(1200f, Strings.Lang.Tr)]
        [TestCase(1080f, Strings.Lang.En)] [TestCase(1200f, Strings.Lang.En)]
        public void EveryMenuScreenFits(float height, Strings.Lang lang)
        {
            Strings.Current = lang;
            var screen = Screen(height);
            var prefs = new GameSettings { PlayerName = "Enes_Emin_1234", Recent = new[] { "192.168.100.200:7770", "100.101.102.103:7771" } };
            var menus = new MenuScreens(screen, new MenuFlow(_ => { }, _ => { }, () => { }, () => { }), prefs, new SaveStore(_dataRoot), null, 5);
            var settings = new SettingsScreen(screen, prefs, () => { }, () => { }, () => { }, new[] { (2560, 1440), (1920, 1080), (1280, 720) }, (2560, 1440));
            var credits = new CreditsScreen(screen, Credits.Load());
            var pause = new PauseMenu(screen, _ => { }, () => { }, () => { }, () => { });
            var found = new List<string>();
            void Look(string name, Scope shown)
            {
                foreach (var s in screen.GetComponentsInChildren<Scope>(true)) s.gameObject.SetActive(s == shown);
                Layout(screen);
                found.AddRange(UiAudit.Check(screen).Select(p => name + ": " + p));
            }
            for (int i = 0; i < menus.Pages.Length; i++) Look(((MenuFlow.Page)i).ToString(), menus.Pages[i]);
            for (int tab = 0; tab < 4; tab++) { settings.Open(tab); Look("Settings tab " + tab, settings.Scope); }
            credits.Open();
            Look("Credits", credits.Scope);
            pause.Open(true);
            Look("Pause (solo)", pause.Scope);
            pause.Open(false);
            Look("Pause", pause.Scope);
            var registry = EG.Data.ContentRegistry.Load();
            var content = registry.Build();
            // T88: the host's lobby, its two lines naming both players by element and role at their longest: Earth for both,
            // neither ready.
            var lobby = new LobbyScreen(screen, content, registry.ColorOf, _ => { }, _ => { }, () => { }, () => { });
            var earth = new LobbyInfo { Elements = new[] { (byte)EG.Core.Element.Earth, (byte)EG.Core.Element.Earth }, IsConnected = new[] { true, true }, IsReady = new bool[2], WantsRematch = new bool[2] };
            lobby.Show(earth, 0, EG.Core.MatchState.Lobby, true, false, MenuFlow.HostLine(new[] { "192.168.100.200" }, 7770));
            Look("Lobby", lobby.Scope);
            // T52: the market's window, every market's stock for every element, each tab with each row described beside it.
            var shop = new ShopScreen(screen, content, _ => { });
            var me = new CharacterView { Gold = 50, Weapon0 = 701, Weapon1 = 704, Weapon2 = 707, HealthPotions = 1, SpellE = 125, Talisman = 985 };
            foreach (var id in content.Shops.Keys)
                foreach (var element in new[] { EG.Core.Element.Fire, EG.Core.Element.Water, EG.Core.Element.Earth, EG.Core.Element.Air })
                {
                    shop.Open(id, me, element);
                    foreach (ShopScreen.Tab tab in System.Enum.GetValues(typeof(ShopScreen.Tab)))
                    {
                        shop.ShowTab(tab);
                        var rows = shop.Rows.Where(r => r.Tab == tab).ToList();
                        if (rows.Count == 0) Look($"Shop {id} {element} {tab}", shop.Scope);
                        foreach (var row in rows) { shop.Select(row.Id); Look($"Shop {id} {element} {row.Id}", shop.Scope); }
                    }
                }
            // T53: the inventory of a character who owns everything: every weapon, every spell of the element, each tab.
            var inventory = new InventoryScreen(screen, content, (_, _) => { }, (_, _) => { });
            var everything = content.Weapons.Keys.Concat(content.SpellSets.Values.SelectMany(set => set.Spells)).ToArray();
            var full = new CharacterView { Gold = 99999, Weapon0 = 703, Weapon1 = 706, Weapon2 = 709, SpellE = 125, SpellR = 124, Talisman = 985,
                                           HealthPotions = 5, ManaPotions = 5, Phoenix = 1 };
            foreach (var element in new[] { EG.Core.Element.Fire, EG.Core.Element.Water, EG.Core.Element.Earth, EG.Core.Element.Air })
            {
                inventory.Open(full, everything, element, prefs.Controls);
                foreach (InventoryScreen.Tab tab in System.Enum.GetValues(typeof(InventoryScreen.Tab)))
                {
                    inventory.ShowTab(tab);
                    Look($"Inventory {element} {tab}", inventory.Scope);
                }
            }
            // T87: a new character's inventory, as the game shows it: one weapon worn, the other slots empty. Every weapon's
            // name alone (ş, ç, g, p and y hang below the line) and "empty" (a word with no capital to balance its p and y).
            foreach (var id in content.Weapons.Keys)
            {
                inventory.Open(new CharacterView { Weapon0 = id }, new[] { id }, EG.Core.Element.Fire, prefs.Controls);
                Look($"Inventory, weapon {id} alone", inventory.Scope);
            }
            Look("Confirm", UiKit.Confirm(screen, Strings.T("menu.new_game"), Strings.T("menu.new_game_text", "Enes_Emin_1234"), Strings.T("ui.yes"), Strings.T("ui.cancel"), null));
            CollectionAssert.IsEmpty(found);
        }

        /// T90, T108 (AC-U2, SPEC-v4 §9.2): the HUD, the direction chosen (A, "carved stone"; AC-U14), fits the 16:9 and the
        /// 16:10 canvas in both languages (its main menu is the main menu: EveryMenuScreenFits). The HUD at its busiest, with
        /// every boss: five-digit numbers, the teammate in Earth (the longest name) out of sight at 999 m, every status, every
        /// stock row, the countdown; the chest's prompt (the hint waits), and once more with both players down, which says so,
        /// at the market with an enemy near. Then each first-level hint alone.
        [Test] public void TheChosenDirectionsHudFits([Values(1080f, 1200f)] float height, [Values] Strings.Lang lang)
        {
            Strings.Current = lang;
            var found = new List<string>();
            var screen = Screen(height);
            var registry = EG.Data.ContentRegistry.Load();
            var content = registry.Build();
            var hud = new Hud(screen, content, registry.ColorOf);
            ushort statuses = 0;
            foreach (var id in content.Statuses.Keys) statuses |= (ushort)(1 << (id - 1));
            var s = new HudState
            {
                BossShown = true, BossHp = 99999, BossMaxHp = 99999, Phase = 1, Hp = 99999, MaxHp = 99999, Mana = 99999, MaxMana = 99999, Alive = true,
                Element = EG.Core.Element.Earth, DashLeft = 2.95f, DashTotal = 3f, Weapons = new ushort[] { 703, 706, 709 }, Held = 706, Statuses = statuses,
                Spells = new[] { new SpellSlot { Id = 101, Left = 0.45f, Total = 0.5f, Cost = 8 }, new SpellSlot { Id = 102, Total = 1f, Cost = 12, PerSecond = true, NoMana = true },
                                 new SpellSlot { Id = 125, Left = 9.95f, Total = 10f, Cost = 34 }, new SpellSlot { Id = 302, Total = 12f, Cost = 30 } },
                Character = new CharacterView { Level = 99, Xp = 99999, XpToNext = 99999, Gold = 99999, HealthPotions = 99, ManaPotions = 99, Phoenix = 1, Talisman = 985, StatPoints = 99 },
                Mate = true, MateAlive = true, MateHp = 99999, MateMaxHp = 99999, MateElement = EG.Core.Element.Earth, MateOnScreen = new Vector2(4000f, 540f), MateDistance = 999f,
                Screen = new Vector2(1920f, height), Countdown = 3, ChestNear = true, Hint = "hint.move", Keys = new GameSettings().Controls,
            };
            void Look(string name)
            {
                hud.Show(s);
                Layout(screen);
                found.AddRange(UiAudit.Check(screen).Select(f => $"HUD, {name}: {f}"));
            }
            foreach (var boss in content.Bosses.Values.Append(content.Boss))
                foreach (bool alive in new[] { true, false })
                {
                    (s.BossId, s.Phase, s.Alive, s.MateAlive, s.ChestNear, s.MarketNear, s.EnemiesNear) = (boss.Id, boss.Phases.Length, alive, alive, alive, !alive, !alive);
                    Look(Strings.Boss(boss.Key) + (alive ? "" : ", down"));
                }
            (s.Alive, s.MateAlive, s.ChestNear, s.MarketNear, s.EnemiesNear) = (true, true, false, false, false);
            foreach (var hint in new[] { "hint.move", "hint.cast", "hint.dash", "hint.potion", "hint.stats" })
            {
                s.Hint = hint;
                Look(hint);
            }
            Assert.AreEqual(Strings.T("hint.stats", Controls.Name(s.Keys[Controls.Act.Stats])), screen.Find("Hud/Hint").GetComponentInChildren<TMP_Text>().text, "the check itself: the last hint shown");
            CollectionAssert.IsEmpty(found);
        }
    }
}
