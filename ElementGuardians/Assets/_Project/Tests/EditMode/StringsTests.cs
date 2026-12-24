using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EG.Client;
using EG.Client.Ui;
using EG.Core;
using EG.Net;
using NUnit.Framework;
using TMPro;
using UnityEngine;

namespace EG.Tests
{
    /// T36 (AC-U5, B2): every content name the game shows comes from the text table, in Turkish and English, never as a
    /// raw key (`map.forest`).
    public class StringsTests
    {
        [TearDown] public void Turkish() => Strings.Current = Strings.Lang.Tr;

        static IEnumerable<string> ContentKeys()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            foreach (var m in c.Maps.Values) yield return m.Key;
            foreach (var b in c.Bosses.Values) yield return b.Key;
            foreach (var s in c.Spells.Values) yield return s.Key;
            foreach (var w in c.Weapons.Values) yield return w.Key;
            foreach (var i in c.Items.Values) yield return i.Key;
            foreach (var t in c.Talismans.Values) yield return t.Key;
            foreach (var s in c.Statuses.Values) yield return s.Key;
        }

        [Test] public void EveryContentNameIsInBothLanguages()
        {
            var keys = ContentKeys().Distinct().ToList();
            Assert.Greater(keys.Count, 50);
            foreach (var lang in new[] { Strings.Lang.Tr, Strings.Lang.En })
            {
                Strings.Current = lang;
                var raw = keys.Where(k => string.IsNullOrWhiteSpace(Strings.Name(k)) || Strings.Name(k) == k || Strings.Name(k).Contains('.')).ToList();
                CollectionAssert.IsEmpty(raw, $"{lang}: no name for {string.Join(", ", raw)}");
                var guardian = Strings.Boss(EG.Data.ContentRegistry.Load().Build().Boss.Key);   // the arena's guardian has no key
                Assert.IsFalse(string.IsNullOrEmpty(guardian) || guardian.Contains('.'), guardian);
            }
        }

        /// B2: the level select names all five biomes (it showed `map.forest` and the rest raw).
        [Test] public void TheFiveBiomesHaveNames()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var names = new Campaign(c).Levels.Select(m => Strings.Name(m.Key)).ToList();
            Assert.AreEqual(5, names.Distinct().Count());
            Assert.AreEqual("Rüzgârlı Yayla", names[0]);
            Strings.Current = Strings.Lang.En;
            Assert.AreEqual("Windy Highland", Strings.Name("map.highland"));
        }

        /// Every UI line has both languages, and the two differ where they should (a missing translation would repeat Turkish).
        [Test] public void EveryUiLineHasBothLanguages()
        {
            foreach (var (key, tr, en) in Strings.All)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(tr) || string.IsNullOrWhiteSpace(en), key);
            }
            Assert.AreEqual(Strings.All.Count(), Strings.All.Select(e => e.key).Distinct().Count(), "no key twice");
        }

        static readonly string[] Fonts = EG.EditorTools.UiImport.Fonts;

        /// AC-U7 (T37): every character of every line, in both languages, is in each of the game's fonts: no glyph missing.
        /// T47: and every character of the credits, licence texts included. T52: and of every line in capitals (a heading, a
        /// button: Strings.Upper), already in the atlas: a glyph added while the game runs is drawn on the GPU, if at all.
        [Test] public void EveryCharacterIsInEveryFont([ValueSource(nameof(Fonts))] string path)
        {
            var font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(path);
            Assert.IsNotNull(font, path + " (EG/Import UI makes it)");
            var capitals = Strings.All.SelectMany(e => e.tr.ToUpper(new System.Globalization.CultureInfo("tr-TR")) + e.en.ToUpperInvariant());
            var text = new string(Strings.All.SelectMany(e => e.tr + e.en).Concat(capitals).Concat(Credits.Load().Shown).Where(c => !char.IsWhiteSpace(c)).Distinct().ToArray());
            Assert.Greater(text.Length, 60);
            font.HasCharacters(text, out uint[] missing, false, false);
            CollectionAssert.IsEmpty(missing ?? new uint[0], $"{path} lacks {string.Concat((missing ?? new uint[0]).Select(u => char.ConvertFromUtf32((int)u)))}");
        }

        /// T47: the credits the game ships are docs/ASSETS.md's credits table as EG/Build credits makes it now. Red after the
        /// table or a licence file changed: run EG/Build credits.
        [Test] public void TheCreditsFileIsTheAssetsTableAsBuilt() =>
            Assert.AreEqual(EG.EditorTools.CreditsBuild.Json(), File.ReadAllText(EG.EditorTools.CreditsBuild.OutPath), "run EG/Build credits");

        /// T47 (SPEC-v3 §7.2): the credits name the team and the advisor under headings of the text table, and hold the
        /// licence text of every OFL font in the game in full (the OFL asks for it to go wherever the font goes).
        [Test] public void TheCreditsHoldTheTeamTheAdvisorAndEveryOflText()
        {
            var credits = Credits.Load();
            Assert.GreaterOrEqual(credits.Sections.Single(s => s.Key == "credits.team").Lines.Length, 2);
            Assert.AreEqual(1, credits.Sections.Single(s => s.Key == "credits.advisor").Lines.Length);
            foreach (var lang in new[] { Strings.Lang.Tr, Strings.Lang.En })
            {
                Strings.Current = lang;
                foreach (var key in credits.Sections.Select(s => s.Key).Append("credits.licences"))
                    Assert.AreNotEqual(key, Strings.T(key), $"{lang}: no heading for {key}");
            }
            var ofl = Directory.GetFiles("Assets", "*OFL*.txt", SearchOption.AllDirectories);
            Assert.GreaterOrEqual(ofl.Length, 3, "Cinzel, Fira Sans, Liberation Sans");
            var texts = credits.Licences.Select(l => l.Text).ToList();
            foreach (var f in ofl) CollectionAssert.Contains(texts, File.ReadAllText(f).Replace("\r\n", "\n").TrimEnd(), f);
        }

        /// AC-U8 (T48): under Scripts/Client no string constant outside the text table holds a letter only Turkish has: a
        /// line the player reads comes from the table, in both languages.
        [Test] public void NoTurkishLettersInClientCodeOutsideTheTable()
        {
            var found = new List<string>();
            foreach (var path in Directory.GetFiles("Assets/_Project/Scripts/Client", "*.cs", SearchOption.AllDirectories))
            {
                if (path.Replace('\\', '/').EndsWith("Ui/Strings.cs")) continue;
                foreach (var (line, text) in Literals(File.ReadAllText(path)))
                    if (text.IndexOfAny("çğıİöşüÇĞÖŞÜ".ToCharArray()) >= 0) found.Add($"{path}:{line}: {text}");
            }
            CollectionAssert.IsEmpty(found);
        }

        [Test] public void TheSourceScanFindsLiteralsAndSkipsComments()
        {
            var src = "// \"yorum ç\"\nvar a = \"düz\"; /* \"ö\" */ char q = '\"'; var b = @\"say \"\"ş\"\"\"; var c = $\"{x} ğ\";\n";
            CollectionAssert.AreEqual(new[] { (2, "düz"), (2, "say \"\"ş\"\""), (2, "{x} ğ") }, Literals(src).ToList());
        }

        /// The string literals of C# source and their lines ("…", @"…", $"…"); comments and character literals are skipped.
        static IEnumerable<(int line, string text)> Literals(string src)
        {
            for (int i = 0; i < src.Length; i++)
            {
                if (src[i] == '/' && i + 1 < src.Length && src[i + 1] == '/') { i = src.IndexOf('\n', i); if (i < 0) yield break; continue; }
                if (src[i] == '/' && i + 1 < src.Length && src[i + 1] == '*') { i = src.IndexOf("*/", i + 2, System.StringComparison.Ordinal); if (i < 0) yield break; i++; continue; }
                if (src[i] == '\'') { i++; while (i < src.Length && src[i] != '\'') i += src[i] == '\\' ? 2 : 1; continue; }
                if (src[i] != '"') continue;
                bool verbatim = (i > 0 && src[i - 1] == '@') || (i > 1 && src[i - 2] == '@');
                int start = i + 1, j = start;
                while (j < src.Length)
                {
                    if (verbatim && src[j] == '"' && j + 1 < src.Length && src[j + 1] == '"') { j += 2; continue; }
                    if (!verbatim && src[j] == '\\') { j += 2; continue; }
                    if (src[j] == '"') break;
                    j++;
                }
                yield return (src.Take(i).Count(c => c == '\n') + 1, src.Substring(start, System.Math.Min(j, src.Length) - start));
                i = j;
            }
        }

        [Test] public void TheLanguageSwitchesEveryLine()
        {
            Assert.AreEqual("Altın yetmiyor.", EG.Client.ShopHints.Message(Reject.NoGold));
            Strings.Current = Strings.Lang.En;
            Assert.AreEqual("Not enough gold.", EG.Client.ShopHints.Message(Reject.NoGold));
            Assert.AreEqual("Server full: two players are already connected.", EG.Client.ClientSession.RejectText("server_full", "1.0.0").text);
        }

        // ---------- T87 (SPEC-v4 §9.1): what a line on screen says, and how much ----------

        /// The lines that may name the machinery (SPEC-v4 §9.1's exceptions, marked so in the table): the connection's
        /// errors, to say why; the multiplayer page's address and firewall lines; the F3 layer; the UI kit's preview.
        static bool Excepted(string key) =>
            new[] { "net.", "server.", "reject.", "fw.", "menu.own", "kit." }.Any(key.StartsWith) || key is "set.net" or "menu.address_hint";

        /// AC-U10: what no line says, in Turkish or in English: the game's genre or how it works inside (co-op, the server,
        /// the AI, the port, ticks, a .bak save), a tier code in a name (T1), the altar the market once was, a player's slot.
        static readonly string[] Banned =
            { @"\bco-?op\b", "sunucu", @"\bservers?\b", "yapay zek[âa]", @"(?-i:\bAI\b)", @"\bport\b", @"\bticks?\b", @"\.bak\b", @"\bT[1-3]\b", @"\bsuna[kğ]", @"\baltars?\b", Slot };

        /// T88: a player named by slot, as a screen writes it (P1) or as the table does (P{0}): players go by element and role.
        const string Slot = @"(?-i:\bP(?:[12]\b|\{\d+\}))";

        static IEnumerable<string> BannedIn(string line) => Banned.Where(b => Regex.IsMatch(line, b, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

        [Test] public void TheTermCheckFindsWordsButNotTheInsidesOfWords()
        {
            CollectionAssert.AreEqual(new[] { @"\bsuna[kğ]" }, BannedIn("Sunağa yaklaş."), "a Turkish ending on the word");
            CollectionAssert.AreEqual(new[] { @"(?-i:\bAI\b)" }, BannedIn("An AI ally"));
            CollectionAssert.IsEmpty(BannedIn("Support · again · Sport · Destek · Esc: kapat"), "port and ai inside other words");
            CollectionAssert.AreEqual(new[] { Slot }, BannedIn("Sen (P{0}): {1}"), "a slot, as the table writes it");
            CollectionAssert.AreEqual(new[] { Slot }, BannedIn("P2  25 m"), "a slot, as a screen shows it");
            CollectionAssert.IsEmpty(BannedIn("MP3 · P10 · Pa{0} · p2"), "P and a digit inside other words");
        }

        /// AC-U10 (T87): no line of the table names the machinery but the exceptions, and there is no slogan under the
        /// title (B12). T88: nor a player's slot.
        [Test] public void NoLineNamesTheMachinery()
        {
            CollectionAssert.IsEmpty(Strings.All.Where(e => e.key.Contains("tagline")).Select(e => e.key), "B12: no slogan");
            var found = Strings.All.Where(e => !Excepted(e.key))
                .SelectMany(e => BannedIn(e.tr).Concat(BannedIn(e.en)).Distinct().Select(b => $"{e.key} {b}: {e.tr} | {e.en}")).ToList();
            CollectionAssert.IsEmpty(found);
        }

        /// AC-U10 (T88, SPEC-v4 §9.1): nor does the code outside the table name a player by slot, and the avatar carries no
        /// label: the "P1 · SEN" over the own head is gone, the gold ring under it says which one is yours.
        [Test] public void NoPlayerIsNamedBySlotAndTheAvatarHasNoLabel()
        {
            var found = new List<string>();
            foreach (var path in Directory.GetFiles("Assets/_Project/Scripts/Client", "*.cs", SearchOption.AllDirectories))
            {
                if (path.Replace('\\', '/').EndsWith("Ui/Strings.cs")) continue;
                foreach (var (line, text) in Literals(File.ReadAllText(path)))
                    if (Regex.IsMatch(text, Slot)) found.Add($"{path}:{line}: {text}");
            }
            CollectionAssert.IsEmpty(found);
            StringAssert.DoesNotContain("TextMeshPro", File.ReadAllText("Assets/_Project/Scripts/Client/AvatarView.cs"), "no text over the avatar");
        }

        /// The words of a line as it is read: a {0} is one; a separator (·, —) and markup (<b>) are none.
        static int Words(string line) =>
            Regex.Replace(line, "<[^>]+>", " ").Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit) || w.Contains('{'));

        /// AC-U11 (T87): a hint, or a line that explains, holds ten words at most in both languages (SPEC-v4 §9.1, B13).
        /// Every line is held to it but the exceptions and what an item for sale is (desc.*: the market describes the one
        /// chosen).
        [Test] public void NoLineRunsPastTenWords()
        {
            Assert.AreEqual(3, Words("<b>{0}</b>  ·  iki — üç"), "the count itself");
            var found = Strings.All.Where(e => !Excepted(e.key) && !e.key.StartsWith("desc."))
                .SelectMany(e => new[] { e.tr, e.en }.Where(l => Words(l) > 10).Select(l => $"{e.key} ({Words(l)}): {l}")).ToList();
            CollectionAssert.IsEmpty(found);
        }

        /// SPEC-v4 §9.1 (T108): a key is shown on its badge, never written in brackets ("[E]  Market").
        [Test] public void NoLineWritesAKeyInBrackets()
        {
            var found = Strings.All.Where(e => Regex.IsMatch(e.tr + "\n" + e.en, @"\[\{\d+\}\]")).Select(e => $"{e.key}: {e.tr} | {e.en}").ToList();
            CollectionAssert.IsEmpty(found);
        }

        /// A hint, or a note, of the table (AC-U11): its key says so.
        static bool IsHint(string key) => !Excepted(key) && (key.Contains("hint") || key.Contains("note") || key.EndsWith("_text"));

        /// A line of the table as a screen shows it: anything in its {0}s.
        static Regex Shown(string line) => new("^" + string.Join(".*", Regex.Split(line, @"\{\d+(?::[^}]*)?\}").Select(Regex.Escape)) + "$", RegexOptions.Singleline);

        /// AC-U11 (T87): no screen shows two hints at once, in any state it has: the menu pages, the lobby, the level select,
        /// the pause menu, the settings, the credits, the market and the inventory. T108: the HUD too, a first-level hint up
        /// by a chest, at the market, and at the market with an enemy near.
        [Test] public void AScreenShowsOneHintAtMost()
        {
            var hints = Strings.All.Where(e => IsHint(e.key)).Select(e => Shown(Strings.T(e.key))).ToList();
            var sound = UiKit.Sound;
            UiKit.Sound = _ => { };   // no audio in edit mode
            var root = UiKit.Root(null, "Hints", 0);
            var saves = Path.Combine(Path.GetTempPath(), "eg-hint-tests-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var found = new List<string>();
                int one = 0;
                void Look(string screen, Component scope)
                {
                    scope.gameObject.SetActive(true);
                    var lines = scope.GetComponentsInChildren<TMP_Text>().Select(t => t.text).Where(t => hints.Any(h => h.IsMatch(t))).ToList();
                    if (lines.Count > 1) found.Add($"{screen}: {string.Join(" | ", lines)}");
                    if (lines.Count == 1) one++;
                }
                var registry = EG.Data.ContentRegistry.Load();
                var c = registry.Build();
                var menus = new MenuScreens(root, new MenuFlow(_ => { }, _ => { }, () => { }, () => { }), new GameSettings { PlayerName = "Enes_01" }, new SaveStore(saves), null, 5);
                foreach (var page in menus.Pages) Look(page.name, page);
                var lobby = new LobbyScreen(root, c, registry.ColorOf, _ => { }, _ => { }, () => { }, () => { });
                var two = new LobbyInfo { Elements = new[] { (byte)Element.Fire, (byte)Element.Water }, IsConnected = new[] { true, true }, IsReady = new bool[2], WantsRematch = new bool[2] };
                foreach (var (state, campaign, solo) in new[] { (MatchState.WaitingForPlayers, true, false), (MatchState.Lobby, false, false), (MatchState.Lobby, true, true), (MatchState.Lobby, true, false) })
                {
                    lobby.Show(two, 0, state, campaign, solo, "10.0.0.5:7770");
                    Look($"Lobby ({state}, campaign {campaign}, solo {solo})", lobby.Scope);
                }
                Look("Level select", new LevelSelectScreen(root, c, registry.ColorOf, _ => { }, () => { }, () => { }).Scope);
                var pause = new PauseMenu(root, _ => { }, () => { }, () => { }, () => { });
                foreach (bool alone in new[] { true, false }) { pause.Open(alone); Look($"Pause (solo {alone})", pause.Scope); }
                var settings = new SettingsScreen(root, new GameSettings(), () => { }, () => { }, () => { }, new[] { (1920, 1080) }, (1920, 1080));
                for (int tab = 0; tab < 4; tab++) { settings.Open(tab); Look($"Settings (tab {tab})", settings.Scope); }
                var credits = new CreditsScreen(root, Credits.Load());
                credits.Open();
                Look("Credits", credits.Scope);
                var shop = new ShopScreen(root, c, _ => { });
                shop.Open(c.Shops.Keys.First(), new CharacterView { Gold = 50 }, Element.Fire);
                Look("Market", shop.Scope);
                var inventory = new InventoryScreen(root, c, (_, _) => { }, (_, _) => { });
                inventory.Open(new CharacterView(), new ushort[0], Element.Fire, new GameSettings().Controls);
                Look("Inventory", inventory.Scope);
                var hud = new Hud(root, c, registry.ColorOf);
                foreach (var (chest, market, enemies) in new[] { (false, false, false), (true, false, false), (false, true, false), (false, true, true) })
                {
                    hud.Show(new HudState { Alive = true, Hint = "hint.move", ChestNear = chest, MarketNear = market, EnemiesNear = enemies,
                                            Character = new CharacterView(), Keys = new GameSettings().Controls, Screen = new Vector2(1920f, 1080f) });
                    Look($"HUD (chest {chest}, market {market}, enemies near {enemies})", hud.Root);
                }
                CollectionAssert.IsEmpty(found);
                Assert.GreaterOrEqual(one, 8, "the check itself: most of these screens show their one hint");
            }
            finally
            {
                UiKit.Sound = sound;
                Object.DestroyImmediate(root.gameObject);
                if (Directory.Exists(saves)) Directory.Delete(saves, true);
            }
        }
    }
}
