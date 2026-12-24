using System.Collections.Generic;
using System.Globalization;
using EG.Net;

namespace EG.Client.Ui
{
    /// Every text the game shows, in Turkish and English (T36, AC-U5). `Name(contentKey)` names content (maps, bosses,
    /// spells, weapons, items, talismans, statuses) by its key; `T(key)` the UI's own lines. A missing key shows itself
    /// (StringsTests keeps every content key in the table). The language is -lang en|tr until the settings screen (T40).
    public static class Strings
    {
        public enum Lang { Tr, En }
        public static Lang Current = GameArgs.Get("-lang", "tr").ToLowerInvariant() == "en" ? Lang.En : Lang.Tr;
        static readonly CultureInfo Turkish = new("tr-TR");

        public static string T(string key) => Table.TryGetValue(key, out var v) ? (Current == Lang.En ? v.en : v.tr) : key;
        public static string T(string key, params object[] args) => string.Format(Current == Lang.Tr ? Turkish : CultureInfo.InvariantCulture, T(key), args);
        public static string Name(string contentKey) => T(contentKey);
        /// A boss's name; the arena test bed's guardian has no key.
        public static string Boss(string key) => Name(string.IsNullOrEmpty(key) ? "boss.ancient_guardian" : key);
        /// An element's name (None: "not chosen").
        public static string Element(EG.Core.Element e) => T(e switch
        {
            EG.Core.Element.Fire => "element.fire", EG.Core.Element.Water => "element.water", EG.Core.Element.Earth => "element.earth",
            EG.Core.Element.Air => "element.air", EG.Core.Element.None => "element.none", _ => "element.arcane",
        });
        /// A player as the game names them (T88, SPEC-v4 §9.1; the client knows no names): element and role, "Su · Şifacı";
        /// no element chosen yet: "seçilmedi".
        public static string Member(EG.Core.Element e) => e is EG.Core.Element.Fire or EG.Core.Element.Water or EG.Core.Element.Earth or EG.Core.Element.Air
            ? Element(e) + " · " + T("role." + e.ToString().ToLowerInvariant()) : Element(e);
        /// Capitals as the language writes them (Turkish: i → İ).
        public static string Upper(string text) => Current == Lang.Tr ? text.ToUpper(Turkish) : text.ToUpperInvariant();

        public static IEnumerable<(string key, string tr, string en)> All { get { foreach (var kv in Table) yield return (kv.Key, kv.Value.tr, kv.Value.en); } }

        static readonly Dictionary<string, (string tr, string en)> Table = new()
        {
            // ---------- levels ----------
            ["map.highland"] = ("Rüzgârlı Yayla", "Windy Highland"), ["map.forest"] = ("Kadim Orman", "Ancient Forest"),
            ["map.desert"] = ("Kum Çölü", "Sand Desert"), ["map.tundra"] = ("Karlı Tundra", "Snowy Tundra"), ["map.volcano"] = ("Yanardağ", "Volcano"),
            // ---------- bosses ----------
            ["boss.ancient_guardian"] = ("Kadim Muhafız", "Ancient Guardian"), ["boss.storm_monolith"] = ("Fırtına Monoliti", "Storm Monolith"),
            ["boss.root_guardian"] = ("Kök Muhafızı", "Root Guardian"), ["boss.sun_sphinx"] = ("Güneş Sfenksi", "Sun Sphinx"),
            ["boss.frost_giant"] = ("Kırağı Devi", "Frost Giant"), ["boss.magma_titan"] = ("Magma Titanı", "Magma Titan"),
            // ---------- spells ----------
            ["fire.ember_bolt"] = ("Kor Oku", "Ember Bolt"), ["fire.flame_stream"] = ("Alev Akımı", "Flame Stream"),
            ["water.tide_orb"] = ("Gelgit Küresi", "Tide Orb"), ["water.healing_spring"] = ("Şifa Pınarı", "Healing Spring"),
            ["earth.stone_shard"] = ("Taş Kıymığı", "Stone Shard"), ["earth.bulwark"] = ("Siper", "Bulwark"),
            ["air.gale_lance"] = ("Rüzgâr Mızrağı", "Gale Lance"), ["air.zephyr_veil"] = ("Zefir Perdesi", "Zephyr Veil"),
            ["sword.combo"] = ("Kılıç Kombosu", "Sword Combo"), ["sword.dash_slash"] = ("Atılma Kesiği", "Dash Slash"),
            ["staff.charged_bolt"] = ("Yüklü Rün", "Charged Rune"), ["staff.push_wave"] = ("İtme Dalgası", "Push Wave"),
            ["fire.fireball"] = ("Ateş Topu", "Fireball"), ["water.tidal_wave"] = ("Gelgit Dalgası", "Tidal Wave"),
            ["earth.boulder"] = ("Kaya Fırlatma", "Boulder Throw"), ["air.cyclone"] = ("Kasırga", "Cyclone"),
            ["fire.flame_ring"] = ("Alev Çemberi", "Flame Ring"), ["water.ice_shard"] = ("Buz Kıymığı", "Ice Shard"),
            ["earth.quake"] = ("Yer Sarsıntısı", "Earthquake"), ["air.storm_ray"] = ("Fırtına Işını", "Storm Ray"),
            ["fire.meteor"] = ("Meteor", "Meteor"), ["water.frost_lance"] = ("Buz Mızrağı", "Frost Lance"),
            ["earth.crystal_spike"] = ("Kristal Diken", "Crystal Spike"), ["air.blizzard"] = ("Tipi", "Blizzard"),
            ["fire.lava_lance"] = ("Lav Mızrağı", "Lava Lance"), ["water.steam_burst"] = ("Buhar Patlaması", "Steam Burst"),
            ["earth.obsidian_shard"] = ("Obsidyen Kıymığı", "Obsidian Shard"), ["air.ash_cloud"] = ("Kül Bulutu", "Ash Cloud"),
            ["fire.eruption"] = ("Püskürme", "Eruption"), ["water.scald_jet"] = ("Kaynar Fışkırma", "Scalding Jet"),
            ["earth.magma_boulder"] = ("Magma Kayası", "Magma Boulder"), ["air.cinder_gale"] = ("Kor Rüzgârı", "Cinder Gale"),
            // ---------- weapons (T87: a name, no tier code; SPEC-v4 §15-7) ----------
            ["book.t1"] = ("Çırak Kitabı", "Apprentice's Book"), ["book.t2"] = ("Bilge Kitabı", "Sage's Book"), ["book.t3"] = ("Kadim Kitap", "Ancient Tome"),
            ["sword.t1"] = ("Demir Kılıç", "Iron Sword"), ["sword.t2"] = ("Rün Kılıcı", "Rune Sword"), ["sword.t3"] = ("Muhafız Kılıcı", "Warden's Sword"),
            ["staff.t1"] = ("Meşe Asa", "Oak Staff"), ["staff.t2"] = ("Kristal Asa", "Crystal Staff"), ["staff.t3"] = ("Yıldız Asası", "Star Staff"),
            // ---------- items and talismans ----------
            ["item.health_potion"] = ("Can İksiri", "Health Potion"), ["item.mana_potion"] = ("Mana İksiri", "Mana Potion"),
            ["item.phoenix_rune"] = ("Anka Rünü", "Phoenix Rune"),
            ["talisman.ember"] = ("Kor Tılsımı", "Ember Talisman"), ["talisman.frost"] = ("Kırağı Tılsımı", "Frost Talisman"),
            ["talisman.root"] = ("Kök Tılsımı", "Root Talisman"), ["talisman.sun"] = ("Güneş Tılsımı", "Sun Talisman"),
            ["talisman.wind"] = ("Rüzgâr Tılsımı", "Wind Talisman"),
            // ---------- statuses ----------
            ["status.burn"] = ("Yanma", "Burn"), ["status.soaked"] = ("Islak", "Soaked"),
            ["status.zephyr_shield"] = ("Kalkan", "Shield"), ["status.zephyr_haste"] = ("Hız", "Haste"),
            // ---------- elements ----------
            ["element.fire"] = ("Ateş", "Fire"), ["element.water"] = ("Su", "Water"), ["element.earth"] = ("Toprak", "Earth"),
            ["element.air"] = ("Hava", "Air"), ["element.arcane"] = ("Kadim", "Arcane"), ["element.none"] = ("seçilmedi", "not chosen"),
            // ---------- lobby and level select (T43) ----------
            ["lobby.title"] = ("Elementini seç", "Choose your element"),
            ["role.fire"] = ("Saldırı", "Attack"), ["role.water"] = ("Şifacı", "Healer"), ["role.earth"] = ("Savunma", "Defence"), ["role.air"] = ("Destek", "Support"),
            ["lobby.you"] = ("Sen", "You"), ["lobby.mate"] = ("Arkadaşın", "Your friend"), ["lobby.ally"] = ("Müttefik", "Ally"),
            ["lobby.self"] = ("Sen: {0} ({1})", "You: {0} ({1})"),   // T88: {0} is Member's "Ateş · Saldırı", no slot
            ["lobby.other"] = ("Takım arkadaşı: {0} ({1})", "Teammate: {0} ({1})"),
            ["lobby.ally_line"] = ("Müttefik: {0} ({1})", "Ally: {0} ({1})"),
            ["lobby.waiting"] = ("Takım arkadaşı bekleniyor…", "Waiting for a teammate…"),
            ["lobby.is_ready"] = ("hazır", "ready"), ["lobby.not_ready"] = ("hazır değil", "not ready"),
            ["lobby.ready"] = ("Hazır", "Ready"), ["lobby.unready"] = ("Hazır değilim", "Not ready"), ["lobby.leave"] = ("Ayrıl", "Leave"),
            ["lobby.hint_waiting"] = ("İkiniz de aynı elementi seçebilirsiniz.", "You may both choose the same element."),
            ["lobby.hint_levels"] = ("İkiniz de hazır olunca bölüm seçimine geçilir.", "Once you are both ready, you choose a level."),
            ["lobby.hint_solo"] = ("Hazır olunca bölüm seçimine geçilir.", "Once you are ready, you choose a level."),
            ["lobby.hint_arena"] = ("İkiniz de hazır olunca 3 saniyelik geri sayım başlar.", "Once you are both ready, a 3-second countdown starts."),
            ["levels.title"] = ("Bölüm seç", "Choose a level"),   // T109: boss, strong, weak and locked are icons
            ["levels.change"] = ("Element değiştir", "Change element"),
            ["levels.hint"] = ("Kilitli bölüm, önceki boss yenilince açılır.", "A locked level opens once the boss before it falls."),
            // ---------- the HUD (T44) ----------
            ["hud.waking"] = ("Uyanıyor…", "Waking…"), ["hud.pair"] = ("{0} / {1}", "{0} / {1}"),
            ["hud.dead"] = ("Öldün: takım arkadaşını izle", "You are down: watch your teammate"),
            ["hud.seconds"] = ("{0:0.0}", "{0:0.0}"), ["hud.gold"] = ("{0} altın", "{0} gold"),
            ["hud.mate_dead"] = ("Düştü", "Down"),   // T88: the teammate's frame says Member's "Su · Şifacı"
            ["hud.marker"] = ("{0}  {1:0} m", "{0}  {1:0} m"),
            ["hud.open_chest"] = ("Sandığı aç", "Open the chest"),   // T108: after the key's badge (SPEC-v4 §9.1)
            ["hint.move"] = ("{0} ile yürü, fareyle nişan al.", "Walk with {0}, aim with the mouse."),
            ["hint.cast"] = ("Sol ve sağ tık büyü atar. Mana zamanla kendiliğinden dolar.", "Left and right click cast. Mana refills by itself."),
            ["hint.dash"] = ("Kenarı parlayan işaretler tehlikedir: {0} ile kaçın.", "Markings with a glowing edge are danger: dodge with {0}."),
            ["hint.potion"] = ("Canın azaldı: {0} ile can iksiri iç.", "Low on health: drink a health potion with {0}."),
            ["hint.stats"] = ("Stat puanın var: {0} ile harca.", "You have stat points: spend them with {0}."),
            ["hit.strong"] = ("ETKİLİ", "EFFECTIVE"), ["hit.weak"] = ("ZAYIF", "WEAK"),
            // ---------- results and the stat screen (T45) ----------
            ["res.victory"] = ("Zafer", "Victory"), ["res.defeat"] = ("Yenilgi", "Defeat"),
            // T110: the time, damage, healing, XP, gold and the level opened are numbers and names by their icons
            ["res.mate_again"] = ("Takım arkadaşın devam etmek istiyor.", "Your teammate wants to go on."),
            ["res.again"] = ("Tekrar oyna", "Play again"), ["res.continue"] = ("Devam", "Continue"), ["res.waiting"] = ("Bekleniyor…", "Waiting…"),
            ["stats.title"] = ("Seviye {0}", "Level {0}"), ["stats.points"] = ("Harcanacak puan: {0}", "Points to spend: {0}"),
            ["stats.picked"] = ("(+{0} seçildi)", "(+{0} picked)"),
            ["stat.strength"] = ("Güç", "Strength"), ["stat.magic"] = ("Büyü", "Magic"), ["stat.vitality"] = ("Dayanıklılık", "Vitality"),
            ["stat.agility"] = ("Çeviklik", "Agility"), ["stat.luck"] = ("Şans", "Luck"),
            ["stats.melee"] = ("Yakın dövüş hasarı", "Melee damage"), ["stats.spell"] = ("Büyü hasarı ve iyileştirme", "Spell damage and healing"),
            ["stats.hp"] = ("Can", "Health"), ["stats.speed"] = ("Bekleme süresi / hız", "Cooldown / speed"), ["stats.luck"] = ("Kritik / altın", "Critical / gold"),
            ["stats.confirm"] = ("Onayla", "Confirm"), ["stats.close"] = ("Kapat ({0})", "Close ({0})"),
            // ---------- the pause menu (T46) ----------
            ["pause.title_solo"] = ("Duraklatıldı", "Paused"), ["pause.title"] = ("Menü", "Menu"),
            ["pause.note_solo"] = ("Oyun sen dönene kadar bekler.", "The game waits until you are back."),
            ["pause.note_multi"] = ("Oyun durmaz: takım arkadaşın oynamaya devam ediyor.", "The game goes on: your teammate is still playing."),
            ["pause.resume"] = ("Devam", "Resume"), ["pause.main"] = ("Ana menüye dön", "Main menu"), ["pause.quit"] = ("Oyundan çık", "Quit the game"),
            // ---------- the credits (T47; their lines are docs/ASSETS.md's) ----------
            ["menu.credits"] = ("Emeği geçenler", "Credits"), ["credits.licences"] = ("Lisans metinleri", "Licence texts"),
            ["credits.team"] = ("Ekip", "Team"), ["credits.advisor"] = ("Danışman", "Advisor"), ["credits.school"] = ("Üniversite", "University"),
            ["credits.fonts"] = ("Yazı tipleri", "Fonts"), ["credits.icons"] = ("Simgeler", "Icons"), ["credits.textures"] = ("Dokular", "Textures"), ["credits.music"] = ("Müzik", "Music"), ["credits.sfx"] = ("Ses efektleri", "Sound effects"), ["credits.software"] = ("Yazılım", "Software"),
            ["credits.hint"] = ("Fare tekerleği ya da ok tuşlarıyla kaydır.", "Scroll with the mouse wheel or the arrow keys."),
            // ---------- the shop ----------
            ["shop.title"] = ("Market", "Market"),
            ["shop.bought"] = ("Satın alındı.", "Bought."), ["shop.not_for_sale"] = ("Bu tüccar bunu satmıyor.", "This merchant does not sell that."),
            ["shop.too_far"] = ("Tüccara yaklaş.", "Come closer to the merchant."),
            ["shop.enemies_near"] = ("Yakında düşman varken tüccar satış yapmaz.", "The merchant will not trade with enemies nearby."),
            ["shop.no_gold"] = ("Altın yetmiyor.", "Not enough gold."), ["shop.stack_full"] = ("Daha fazlasını taşıyamazsın.", "You cannot carry more."),
            ["shop.owned"] = ("Bu zaten sende.", "You already have this."),
            ["shop.wrong_element"] = ("Bu büyü senin elementine ait değil.", "This spell is not of your element."),
            ["shop.dead"] = ("Önce ayağa kalkmalısın.", "Get back on your feet first."), ["shop.wrong_state"] = ("Şu an satın alınamaz.", "Nothing can be bought right now."),
            ["shop.price"] = ("{0} altın", "{0} gold"), ["shop.price_status"] = ("{0}  ·  {1}", "{0}  ·  {1}"),
            // ---------- the market's window (T52) ----------
            ["shop.hint"] = ("Market", "Market"),   // T108: after the key's badge
            ["shop.hint_enemies"] = ("Yakında düşman var: market kapalı", "Enemies nearby: the market is closed"),
            ["shop.tab.weapons"] = ("Silahlar", "Weapons"), ["shop.tab.spells"] = ("Büyüler", "Spells"),
            ["shop.tab.potions"] = ("İksirler", "Potions"), ["shop.tab.special"] = ("Özel", "Special"),
            ["shop.none"] = ("Bu sekmede satılık bir şey yok.", "Nothing for sale in this tab."),
            ["shop.buy_hint"] = ("Tıkla ya da Enter: satın al   ·   Esc: kapat", "Click or Enter: buy   ·   Esc: close"),
            ["shop.status.buyable"] = ("Alınabilir", "Can buy"), ["shop.status.equipped"] = ("Kuşanılı", "Equipped"),
            ["shop.status.no_gold"] = ("Altın yetmiyor", "Not enough gold"), ["shop.status.full"] = ("Taşıyamazsın", "Cannot carry more"),
            ["shop.compare.weapon"] = ("Elindeki: {0} ({1}). Yenisi onun yerini alır.", "In hand: {0} ({1}). The new one takes its place."),
            ["shop.compare.weapon_kept"] = ("Elindeki: {0} ({1})", "In hand: {0} ({1})"),
            ["shop.compare.no_weapon"] = ("Bu türden silahın yok: boş bir yuvaya girer.", "No weapon of this kind: it takes a free slot."),
            ["shop.compare.spells"] = ("Büyü yuvaların: {0} / {1}. Yeni büyü boş yuvaya girer.", "Spell slots: {0} / {1}. New spells take a free one."),
            ["shop.compare.empty"] = ("boş", "empty"),
            ["shop.compare.talisman"] = ("Taktığın: {0}. Yenisi onun yerini alır.", "Worn: {0}. The new one replaces it."),
            ["shop.compare.no_talisman"] = ("Takılı tılsımın yok.", "You wear no talisman."),
            ["shop.compare.count"] = ("Taşıdığın: {0} / {1}", "You carry: {0} / {1}"),
            // what an item does, from its data
            ["fx.weapon"] = ("Hasar %{0:0}", "Damage {0:0}%"),
            ["fx.projectile"] = ("{0:0} hasar  ·  {1:0} mana  ·  {2:0.#} sn bekleme", "{0:0} damage  ·  {1:0} mana  ·  {2:0.#} s cooldown"),
            ["fx.area"] = ("{0:0} hasar, {1:0.#} m alan  ·  {2:0} mana", "{0:0} damage over {1:0.#} m  ·  {2:0} mana"),
            ["fx.beam"] = ("Saniyede {0:0} hasar  ·  saniyede {1:0} mana", "{0:0} damage a second  ·  {1:0} mana a second"),
            ["fx.health"] = ("Can yeniler: %{0:0}", "Restores {0:0}% health"), ["fx.mana"] = ("Mana yeniler: %{0:0}", "Restores {0:0}% mana"),
            ["fx.revive"] = ("Bir kez diriltir", "Revives you once"),
            // ---------- the inventory (T53) ----------
            ["inv.title"] = ("Envanter", "Inventory"), ["inv.worn"] = ("Kuşanılanlar", "Equipped"),
            ["inv.with"] = ("{0} ({1})", "{0} ({1})"), ["inv.count"] = ("{0}: {1}", "{0}: {1}"), ["inv.detail"] = ("<b>{0}</b>: {1}", "<b>{0}</b>: {1}"),
            ["inv.none"] = ("Burada henüz bir şey yok. Marketler satar.", "Nothing here yet. Markets sell them."),
            ["inv.hint"] = ("Yuvanın düğmesi eşyayı oraya geçirir   ·   {0} ya da Esc: kapat", "Slot buttons move the item there   ·   {0} or Esc: close"),
            // a short description of everything for sale
            ["desc.book"] = ("Büyü kitabı: elementinin iki temel büyüsünü yapar; üst kademesi daha sert vurur.", "A spellbook: casts your element's two basic spells; a higher tier hits harder."),
            ["desc.sword"] = ("Kılıç: yakında üst üste vurur; sağ tıkla atılıp keser.", "A sword: strikes in a combo up close; right click lunges and slashes."),
            ["desc.staff"] = ("Asa: basılı tutup yüklü bir ok fırlatır; sağ tıkla düşmanları iten bir dalga yayar.", "A staff: hold to charge a bolt, then let go; right click sends out a wave that pushes enemies back."),
            ["desc.item.health_potion"] = ("İçince yaraların kapanır.", "Drink it and your wounds close."),
            ["desc.item.mana_potion"] = ("İçince manan dolar.", "Drink it and your mana fills up."),
            ["desc.item.phoenix_rune"] = ("Kendiliğinden çalışır: düştüğünde seni yeniden ayağa kaldırır.", "Works on its own: when you fall it raises you again."),
            ["desc.talisman.wind"] = ("Rüzgârın hafifliği: daha hızlı koşarsın.", "The wind's lightness: you run faster."),
            ["desc.talisman.root"] = ("Köklerin dayanıklılığı: canın artar.", "The roots' endurance: you have more health."),
            ["desc.talisman.sun"] = ("Güneşin gücü büyülerine geçer.", "The sun's strength flows into your spells."),
            ["desc.talisman.frost"] = ("Kırağı seni sudan korur.", "Frost guards you against water."),
            ["desc.talisman.ember"] = ("Kor seni ateşten korur.", "Embers guard you against fire."),
            ["desc.fire.fireball"] = ("Bir ateş topu fırlatır; vurduğunu tutuşturur.", "Hurls a fireball that sets its target burning."),
            ["desc.water.tidal_wave"] = ("Hedefe bir dalga çarptırır; yakaladığını ıslatır.", "Crashes a wave down on the target, soaking whoever it catches."),
            ["desc.earth.boulder"] = ("Ağır bir kaya fırlatır.", "Throws a heavy boulder."),
            ["desc.air.cyclone"] = ("Hedefte dönen bir kasırga açar; içindekileri hırpalar.", "Opens a spinning cyclone at the target that batters those inside."),
            ["desc.fire.flame_ring"] = ("Yere bir alev halkası çizer; içinde kalanı yakar.", "Draws a ring of fire on the ground; whoever stays in it burns."),
            ["desc.water.ice_shard"] = ("Hızlı bir buz kıymığı fırlatır; vurduğunu ıslatır.", "Fires a quick ice shard that soaks its target."),
            ["desc.earth.quake"] = ("Bir an sonra yeri sarsar; geniş bir alana ağır vurur.", "Shakes the ground a moment later, hitting hard over a wide area."),
            ["desc.air.storm_ray"] = ("Basılı tuttukça önündekini delen bir fırtına ışını.", "A storm ray that tears through what is in front of you while you hold it."),
            ["desc.fire.meteor"] = ("Hedefe bir göktaşı düşürür; düştüğü yer alev alır.", "Calls a meteor down on the target; where it lands catches fire."),
            ["desc.water.frost_lance"] = ("Basılı tuttukça akan dondurucu bir mızrak; vurduğunu ıslatır.", "A freezing lance that flows while you hold it and soaks what it hits."),
            ["desc.earth.crystal_spike"] = ("Keskin bir kristal diken fırlatır.", "Shoots a sharp crystal spike."),
            ["desc.air.blizzard"] = ("Hedefte bir süre esen bir tipi; içindekileri ıslatır.", "A blizzard that rages at the target for a while, soaking those inside."),
            ["desc.fire.lava_lance"] = ("Basılı tuttukça akan bir lav mızrağı; vurduğunu yakar.", "A lance of lava that flows while you hold it and sets what it hits burning."),
            ["desc.water.steam_burst"] = ("Hedefte kaynar bir buhar patlatır; yakaladığını ıslatır.", "Bursts scalding steam at the target, soaking whoever it catches."),
            ["desc.earth.obsidian_shard"] = ("Obsidyenden keskin bir kıymık fırlatır.", "Fires a keen shard of obsidian."),
            ["desc.air.ash_cloud"] = ("Hedefte boğucu bir kül bulutu bırakır; içindekileri yıpratır.", "Leaves a choking ash cloud at the target that wears down those inside."),
            ["desc.fire.eruption"] = ("Bir an sonra yeri patlatır; geniş bir alanı yakar.", "Makes the ground erupt a moment later, setting a wide area burning."),
            ["desc.water.scald_jet"] = ("Basılı tuttukça kaynar su püskürtür; vurduğunu ıslatır.", "Sprays scalding water while you hold it, soaking what it hits."),
            ["desc.earth.magma_boulder"] = ("Kızgın bir magma kayası fırlatır; vurduğunu yakar.", "Hurls a red-hot magma boulder that sets its target burning."),
            ["desc.air.cinder_gale"] = ("Basılı tuttukça kor taşıyan bir rüzgâr estirir.", "Blows an ember-laden gale while you hold it."),
            ["talisman.speed"] = ("hız +%{0:0}", "speed +{0:0}%"), ["talisman.spell"] = ("büyü +%{0:0}", "spells +{0:0}%"),
            ["talisman.hp"] = ("can +{0}", "health +{0}"), ["talisman.resist"] = ("{0} direnci +%{1:0}", "{0} resistance +{1:0}%"),
            // ---------- loot ----------
            ["loot.gold"] = ("+{0:0} altın", "+{0:0} gold"), ["loot.potion"] = ("iksir", "potion"), ["loot.rare"] = ("nadir eşya!", "rare item!"),
            // ---------- connection (net.*, server.*, reject.*: SPEC-v4 §9.1's exception, they may name the server and the
            // port to say what went wrong; StringsTests.Excepted) ----------
            ["net.idle"] = ("Bağlı değil", "Not connected"), ["net.lost"] = ("Bağlantı yok", "No connection"),
            ["net.connecting"] = ("Bağlanıyor: {0} ({1} sn)", "Connecting: {0} ({1} s)"),
            ["net.awaiting_slot"] = ("Bağlandı, oyuncu yeri bekleniyor…", "Connected, waiting for a player slot…"),
            ["net.connected"] = ("Bağlı: {0} · Oyuncu {1}", "Connected: {0} · Player {1}"),
            ["net.start_failed"] = ("Bağlantı başlatılamadı. Adresi kontrol edin.", "The connection could not be started. Check the address."),
            ["net.timeout"] = ("Sunucuya ulaşılamadı ({0:0} sn zaman aşımı). Sunucunun çalıştığını ve adresin doğru olduğunu kontrol edin.",
                               "The server could not be reached ({0:0} s timeout). Check that it is running and that the address is right."),
            ["net.connect_failed"] = ("Sunucuya bağlanılamadı.", "Could not connect to the server."),
            ["net.dns_failed"] = ("Sunucu adresi bulunamadı: {0}", "Server address not found: {0}"),   // T128 (AC-OJ3): a name that does not resolve
            ["net.connection_lost"] = ("Sunucu bağlantısı koptu.", "The connection to the server was lost."),
            ["net.rtt"] = ("RTT {0} ms · indirme {1:0.0} KB/s · sunucu tick {2:0.00} ms · {3} FPS", "RTT {0} ms · down {1:0.0} KB/s · server tick {2:0.00} ms · {3} FPS"),   // T77: the F3 layer
            ["server.no_port"] = ("Sunucu için boş port bulunamadı: {0}-{1} arası dolu.", "No free port for the server: {0}-{1} are all taken."),
            ["server.no_exe"] = ("Sunucu dosyası bulunamadı: {0}", "The server file was not found: {0}"),
            ["server.start_failed"] = ("Sunucu başlatılamadı: {0} ({1})", "The server could not be started: {0} ({1})"),
            ["server.closed"] = ("Sunucu başlarken kapandı. Ayrıntı: {0}", "The server closed while starting. Details: {0}"),
            ["server.not_ready"] = ("Sunucu {0:0} sn içinde hazır olmadı. Ayrıntı: {1}", "The server was not ready within {0:0} s. Details: {1}"),
            ["lobby.host_line"] = ("Arkadaşının bağlanacağı adres:  <b>{0}</b>", "Your friend connects to:  <b>{0}</b>"),
            ["lobby.host_none"] = ("Bu bilgisayarda ağ bağlantısı görünmüyor: arkadaşın katılamaz.", "This computer shows no network connection: your friend cannot join."),
            ["reject.server_full"] = ("Sunucu dolu: iki oyuncu zaten bağlı.", "Server full: two players are already connected."),
            ["reject.match_in_progress"] = ("Maç devam ediyor, şu an katılamazsınız.", "A match is in progress; you cannot join now."),
            ["reject.version_mismatch"] = ("Sürümler farklı: sende {0}, sunucuda {1}. İki bilgisayarda da aynı sürüm olmalı.",
                                           "Versions differ: you have {0}, the server {1}. Both computers need the same version."),
            ["reject.content_mismatch"] = ("Oyun içeriği sunucudakiyle uyuşmuyor. İki bilgisayarda da aynı sürüm ve aynı dosyalar olmalı.",
                                           "The game content does not match the server's. Both computers need the same version and files."),
            ["reject.bad_name"] = ("Ad yalnızca harf, rakam, _ ve - içerebilir (en fazla 16).", "A name may hold only letters, digits, _ and - (16 at most)."),
            ["reject.name_in_use"] = ("Bu adla bağlı bir oyuncu zaten var.", "A player with this name is already connected."),
            ["reject.flood"] = ("Sunucu bağlantıyı kesti: çok fazla mesaj gönderildi.", "The server closed the connection: too many messages."),
            ["reject.host_left"] = ("Oyunu kuran oyuncu ayrıldı, oyun sona erdi. İlerlemen kaydedildi.", "The host left and the game ended. Your progress is saved."),
            ["reject.other"] = ("Sunucu bağlantıyı reddetti ({0}).", "The server refused the connection ({0})."),
            // ---------- the menu pages (T5, T39) ----------
            ["menu.title"] = ("Element\nMuhafızları", "Element\nGuardians"),
            ["menu.solo"] = ("Tek oyunculu", "Single player"), ["menu.multi"] = ("Çok oyunculu", "Multiplayer"), ["menu.quit"] = ("Çıkış", "Quit"),
            ["menu.version"] = ("Sürüm {0}", "Version {0}"), ["menu.back"] = ("Geri", "Back"), ["menu.name"] = ("Oyuncu adı", "Player name"),
            ["menu.solo_text"] = ("Yanında bir müttefikle savaşırsın.", "An ally fights at your side."),
            ["menu.save"] = ("Kayıt: seviye {0} · {1}/{2} biyom açık", "Save: level {0} · {1}/{2} biomes open"),
            ["menu.no_save"] = ("Kayıt yok: yeni bir karakterle başlarsın.", "No save: you begin with a new character."),
            ["menu.start"] = ("Başla", "Start"), ["menu.continue"] = ("Devam et", "Continue"), ["menu.new_game"] = ("Yeni oyun", "New game"),
            ["menu.new_game_text"] = ("{0} adlı kayıt kenara alınır, yeni karakterle başlarsın. Emin misin?", "Set {0}'s save aside and start with a new character?"),
            ["menu.host"] = ("Oyun kur", "Host a game"), ["menu.host_continue"] = ("Devam et ve kur", "Continue and host"), ["menu.host_new"] = ("Yeni oyun kur", "Host a new game"),
            // the multiplayer page's address and firewall lines (menu.address_hint, menu.own*, fw.*): SPEC-v4 §9.1's exception
            ["menu.join"] = ("Oyuna katıl", "Join a game"), ["menu.address"] = ("Adres", "Address"), ["menu.address_hint"] = ("Adres ya da adres:port", "Address or address:port"),
            ["menu.connect"] = ("Bağlan", "Connect"), ["menu.recent"] = ("Son adresler", "Recent addresses"), ["menu.copy"] = ("Kopyala", "Copy"),
            ["menu.own"] = ("Oyun bu bilgisayarda açılır. Arkadaşın şu adrese bağlanır:", "The game opens on this computer. Your friend connects to:"),
            ["menu.own_none"] = ("Bu bilgisayarda ağ bağlantısı görünmüyor: arkadaşının katılabilmesi için aynı ağda olmalısınız.",
                                 "This computer shows no network connection: to join, your friend must be on the same network."),
            ["menu.closing"] = ("Önceki oyun kapanıyor…", "The last game is closing…"), ["menu.starting"] = ("Hazırlanıyor…", "Getting ready…"),
            ["fw.allowed"] = ("Güvenlik duvarı: bu oyuna izin var.", "Firewall: this game is allowed."),
            ["fw.no_rule"] = ("Güvenlik duvarında bu oyun için izin yok: arkadaşın bağlanamayabilir.", "The firewall has no rule for this game: your friend may not get in."),
            ["fw.blocked"] = ("Güvenlik duvarı bu oyunu engelliyor: arkadaşın bağlanamaz.", "The firewall blocks this game: your friend cannot get in."),
            ["fw.checking"] = ("Güvenlik duvarı denetleniyor…", "Checking the firewall…"), ["fw.unknown"] = ("Güvenlik duvarının durumu okunamadı.", "The firewall's state could not be read."),
            ["fw.fix"] = ("İzin ekle (yönetici onayı ister)", "Allow it (asks for an administrator)"), ["fw.fixing"] = ("Windows onayı bekleniyor…", "Waiting for Windows…"),
            // ---------- the settings screen (T41) ----------
            ["menu.settings"] = ("Ayarlar", "Settings"), ["set.close"] = ("Kapat", "Close"), ["set.defaults"] = ("Varsayılanlara dön", "Back to defaults"),
            ["set.display"] = ("Görüntü", "Display"), ["set.sound"] = ("Ses", "Sound"), ["set.controls"] = ("Kontroller", "Controls"), ["set.game"] = ("Oyun", "Game"),
            ["set.size"] = ("Çözünürlük", "Resolution"), ["set.size_value"] = ("{0} x {1}", "{0} x {1}"), ["set.desktop"] = ("Masaüstü ({0} x {1})", "Desktop ({0} x {1})"),
            ["set.mode"] = ("Ekran kipi", "Display mode"), ["set.fullscreen"] = ("Tam ekran pencere", "Full-screen window"), ["set.windowed"] = ("Pencere", "Window"),
            ["set.vsync"] = ("Dikey eşitleme (VSync)", "Vertical sync (VSync)"), ["set.fps"] = ("Kare sınırı", "Frame rate limit"), ["set.fps_free"] = ("Sınırsız", "Unlimited"),
            ["set.quality"] = ("Kalite", "Quality"), ["set.low"] = ("Düşük", "Low"), ["set.medium"] = ("Orta", "Medium"), ["set.high"] = ("Yüksek", "High"),
            ["set.master"] = ("Ana ses", "Master volume"), ["set.music"] = ("Müzik", "Music"), ["set.effects"] = ("Efektler", "Effects"),
            ["set.mute"] = ("Pencere arkadayken sessiz", "Mute in the background"),
            ["set.lang"] = ("Dil", "Language"), ["set.tr"] = ("Türkçe", "Türkçe"), ["set.en"] = ("English", "English"), ["set.shake"] = ("Ekran sarsıntısı", "Screen shake"), ["set.numbers"] = ("Hasar sayıları", "Damage numbers"),
            ["set.net"] = ("Ağ katmanı (F3)", "Network overlay (F3)"),   // the F3 layer's name: SPEC-v4 §9.1's exception
            ["set.keep_title"] = ("Görüntü ayarı", "Display setting"),
            ["set.keep_text"] = ("Yeni görüntü kalsın mı? {0} saniye içinde onaylanmazsa eskisine dönülür.", "Keep the new display? It reverts in {0} seconds."),
            ["set.keep"] = ("Kalsın", "Keep"), ["set.undo"] = ("Geri al", "Undo"),
            ["set.press_key"] = ("Bir tuşa bas (Esc: vazgeç)", "Press a key (Esc: cancel)"),
            ["ctl.fixed"] = ("Sabit tuşlar: fare tuşları (büyü), tekerlek (silah), F12 (ekran görüntüsü).",
                             "Fixed keys: mouse buttons (spells), wheel (weapons), F12 (screenshot)."),
            ["ctl.conflict"] = ("{0}: {1} ve {2} aynı tuşta.", "{0}: {1} and {2} are on the same key."),
            ["act.up"] = ("Yukarı", "Up"), ["act.down"] = ("Aşağı", "Down"), ["act.left"] = ("Sola", "Left"), ["act.right"] = ("Sağa", "Right"),
            ["act.dash"] = ("Kaçınma", "Dodge"), ["act.interact"] = ("Etkileşim (market, sandık)", "Interact (market, chest)"),
            ["act.spelle"] = ("Büyü yuvası 1", "Spell slot 1"), ["act.spellr"] = ("Büyü yuvası 2", "Spell slot 2"),
            ["act.weapon1"] = ("Silah 1", "Weapon 1"), ["act.weapon2"] = ("Silah 2", "Weapon 2"), ["act.weapon3"] = ("Silah 3", "Weapon 3"),
            ["act.healthpotion"] = ("Can iksiri", "Health potion"), ["act.manapotion"] = ("Mana iksiri", "Mana potion"),
            ["act.stats"] = ("Statlar", "Stats"), ["act.inventory"] = ("Envanter", "Inventory"), ["act.pause"] = ("Menü", "Menu"),
            ["key.space"] = ("Boşluk", "Space"), ["key.up"] = ("Yukarı ok", "Up arrow"), ["key.down"] = ("Aşağı ok", "Down arrow"),
            ["key.left"] = ("Sol ok", "Left arrow"), ["key.right"] = ("Sağ ok", "Right arrow"),
            // ---------- the UI kit (T38) and its preview (-ui-kit; kit.*: a development page, SPEC-v4 §9.1's exception) ----------
            ["ui.yes"] = ("Evet", "Yes"), ["ui.cancel"] = ("Vazgeç", "Cancel"), ["ui.percent"] = ("%{0:0}", "{0:0}%"),
            ["kit.title"] = ("Arayüz kiti", "UI kit"),
            ["kit.fonts"] = ("Başlıklar {0}, metin {1} · ÇĞİÖŞÜ çğıöşü · Esc: kapat", "Headings {0}, text {1} · ÇĞİÖŞÜ çğıöşü · Esc: close"),
            ["kit.buttons"] = ("Düğmeler", "Buttons"), ["kit.normal"] = ("Normal", "Normal"), ["kit.hover"] = ("Üzerinde", "Hover"),
            ["kit.pressed"] = ("Basılı", "Pressed"), ["kit.disabled"] = ("Devre dışı", "Disabled"), ["kit.focus"] = ("Odak", "Focus"),
            ["kit.choices"] = ("Seçimler", "Choices"), ["kit.vsync"] = ("Dikey eşitleme", "VSync"), ["kit.shake"] = ("Ekran sarsıntısı", "Screen shake"),
            ["kit.music"] = ("Müzik", "Music"), ["kit.quality"] = ("Kalite", "Quality"),
            ["kit.low"] = ("Düşük", "Low"), ["kit.medium"] = ("Orta", "Medium"), ["kit.high"] = ("Yüksek", "High"),
            ["kit.text"] = ("Metin", "Text"), ["kit.name"] = ("Oyuncu adı", "Player name"), ["kit.address"] = ("Adres", "Address"),
            ["kit.address_hint"] = ("ör. 192.168.1.20:7770", "e.g. 192.168.1.20:7770"), ["kit.tip"] = ("İpucu", "Tooltip"),
            ["kit.tip_text"] = ("Fare ya da klavye odağı bir an durunca görünür.", "Shown when the pointer or the keyboard focus rests a moment."),
            ["kit.dialog"] = ("Onay penceresi", "Confirmation"), ["kit.open"] = ("Pencereyi aç", "Open it"),
            ["kit.dialog_text"] = ("Arkadaki her şeyi gölgeler; odak içinde kalır, Esc vazgeçer.", "It shades everything behind; the focus stays inside, Esc cancels."),
            ["kit.new_game"] = ("Yeni oyun", "New game"),
            ["kit.new_game_text"] = ("Kayıt bir kenara alınır ve yeni bir oyun başlar. Emin misin?", "The save is set aside and a new game begins. Are you sure?"),
            ["kit.ready"] = ("Hazır", "Ready"), ["kit.failed"] = ("Bağlantı kurulamadı", "Could not connect"),
            ["kit.icons"] = ("Simgeler", "Icons"), ["kit.sound"] = ("Ses", "Sound"), ["kit.game"] = ("Oyun", "Game"),
            ["kit.master"] = ("Ana ses", "Master"), ["kit.effects"] = ("Efektler", "Effects"),
        };
    }
}
