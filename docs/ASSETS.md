# Asset kaynakları ve kullanım hakları

Oyundaki görsel ve işitsel içeriğin çoğu bu repodaki betiklerle üretildi. Ücretli içerik kullanılmadı. Üçüncü taraf dosyalar yalnız CC0 ya da OFL lisanslı (bir de motor ve kütüphane dosyaları); her biri aşağıda kaynağı ve lisansıyla yazılı. Yeni bir üçüncü taraf dosya repoya girmeden önce buraya yazılır (SPEC-v3 §13); `AssetsTableTests` `Art/Fonts` ve `Art/Ui` altındaki her dosyanın ve oyunun her ses dosyasının burada bir satırı olduğunu denetler.

| İçerik | Kaynak (bu repoda) | Araç | Hak |
|---|---|---|---|
| Dört büyücü: mesh, armature, 6 animasyon | `ArtSource/blender/build_mages.py` → `ElementGuardians/Assets/_Project/Art/Models/Mages/*.fbx` | Blender 5.2.2 LTS (bpy, arka plan modu) | Proje için üretildi |
| Beş biyomun kitleri, boss'ları ve market binası (T33–T50; T56, T61, T63, T65, T67: Yayla'nın, Orman'ın, Çöl'ün, Tundra'nın ve Yanardağ'ın ayrıntı katmanı; tabeladaki "MARKET" harfleri de betikle çizildi, yazı tipi kullanılmadı) | `ArtSource/blender/build_<biyom>.py`, `build_<boss>.py`, `build_market.py` → `ElementGuardians/Assets/_Project/Art/Biomes/*/`, `Art/Bosses/` | Blender 5.2.2 LTS (bpy, arka plan modu) | Proje için üretildi |
| Arena, sütunlar, Kadim Muhafız, büyü şekilleri, Siper duvarı | `Scripts/Client/ArenaView.cs`, `BossView.cs`, `Shapes.cs`, `SpellShapes.cs` (çalışma zamanında prosedürel) | Unity C# | Proje için üretildi |
| Dokular (taş, çatlak, kumaş, rün şeridi, parıltı, beam, zemin işaretleri) | `ArtSource/textures/gen_textures.py` → `Art/Textures/*.png` | Python 3.12 + Pillow + numpy | Proje için üretildi |
| Shader'lar | `Art/Shaders/EG_Stylized.shader`, `EG_Effect.shader`, `EG_Ground.shader` (T55, zemin), `EG_Surface.shader` (T65, buz; T67, lav) | Elle yazılmış HLSL (URP kütüphanesi) | Proje için üretildi |
| Ses efektleri ve müzik | `Scripts/Client/Sfx.cs`, `Audio.cs`: olay → ses ve durum → parça tabloları (T71). Kodla sentezlenen eski tonlar kaldırıldı. Müzik T72'de, efektler T73'te geldi (aşağıda, **Müzik** ve **Ses efektleri**) | Unity C# | Proje için üretildi |
| Arayüz fontu | `Assets/TextMesh Pro/Fonts/LiberationSans.ttf` (TMP Essential Resources) | Unity TextMesh Pro | SIL Open Font License, `LiberationSans - OFL.txt` |
| Ağ kütüphanesi | `Assets/FishNet/` (FishNet 4.7.3R) | FirstGearGames | `Assets/FishNet/LICENSE.txt` |

Yeniden üretim:
```
blender --background --factory-startup --python ArtSource/blender/build_mages.py -- [--preview]
python ArtSource/textures/gen_textures.py
```
Ardından Unity'de `EG/Run Project Setup` menüsünü veya `-executeMethod EG.EditorTools.ProjectSetup.Run` komutunu çalıştırın. Bu adım FBX içe aktarma ayarlarını, materyalleri ve prefab'ları yeniden kurar.

## Arayüz: yazı tipleri, çerçeveler ve ikonlar (T37)

Başlıklar Cinzel (serif), gövde Fira Sans (sans); ikisi de SIL Open Font License 1.1 ve Türkçe karakterleri tam (`StringsTests.EveryCharacterIsInEveryFont`). Çerçeveler ve dokuz ikon (su, toprak, asa, anka rünü; T90: üç büyü türü ve farenin iki tuşu) betikle üretildi; öteki ikonlar Kenney'nin üç CC0 paketinden (OpenGameArt) alındı, yeniden adlandırıldı ve aynı 128 px tuvale sığdırıldı.

| Dosya (`ElementGuardians/Assets/_Project/Art/` altında) | Kaynak | Lisans |
|---|---|---|
| `Fonts/Cinzel/Cinzel-Variable SDF Logo.mat` | `Scripts/Editor/UiImport.cs` (T90): Cinzel SDF malzemesinin harflerin altına yumuşak gölge eklenmiş kopyası (logo) | SIL OFL 1.1 (`Fonts/Cinzel/OFL.txt`) |
| `Fonts/Cinzel/Cinzel-Variable SDF.asset` | `Scripts/Editor/UiImport.cs` ile `Cinzel-Variable.ttf` dosyasından üretilen TMP SDF yazı tipi varlığı | SIL OFL 1.1 (`Fonts/Cinzel/OFL.txt`) |
| `Fonts/Cinzel/Cinzel-Variable.ttf` | Cinzel (The Cinzel Project Authors), [google/fonts](https://github.com/google/fonts/tree/main/ofl/cinzel) `Cinzel[wght].ttf` (adı değiştirildi) | SIL OFL 1.1 (`Fonts/Cinzel/OFL.txt`) |
| `Fonts/Cinzel/OFL.txt` | Cinzel (The Cinzel Project Authors): lisans metni, [google/fonts](https://github.com/google/fonts/tree/main/ofl/cinzel) | SIL OFL 1.1 (`Fonts/Cinzel/OFL.txt`) |
| `Fonts/FiraSans/FiraSans-Regular SDF.asset` | `Scripts/Editor/UiImport.cs` ile `FiraSans-Regular.ttf` dosyasından üretilen TMP SDF yazı tipi varlığı | SIL OFL 1.1 (`Fonts/FiraSans/OFL.txt`) |
| `Fonts/FiraSans/FiraSans-Regular.ttf` | Fira Sans (The Mozilla Foundation, Telefonica S.A.), [google/fonts](https://github.com/google/fonts/tree/main/ofl/firasans) `FiraSans-Regular.ttf` | SIL OFL 1.1 (`Fonts/FiraSans/OFL.txt`) |
| `Fonts/FiraSans/FiraSans-SemiBold SDF.asset` | `Scripts/Editor/UiImport.cs` ile `FiraSans-SemiBold.ttf` dosyasından üretilen TMP SDF yazı tipi varlığı | SIL OFL 1.1 (`Fonts/FiraSans/OFL.txt`) |
| `Fonts/FiraSans/FiraSans-SemiBold.ttf` | Fira Sans (The Mozilla Foundation, Telefonica S.A.), [google/fonts](https://github.com/google/fonts/tree/main/ofl/firasans) `FiraSans-SemiBold.ttf` | SIL OFL 1.1 (`Fonts/FiraSans/OFL.txt`) |
| `Fonts/FiraSans/OFL.txt` | Fira Sans (The Mozilla Foundation, Telefonica S.A.): lisans metni, [google/fonts](https://github.com/google/fonts/tree/main/ofl/firasans) | SIL OFL 1.1 (`Fonts/FiraSans/OFL.txt`) |
| `Ui/Frames/borders.json` | `ArtSource/textures/gen_ui.py`: 9 dilim kenarları (`UiImport.cs` okur) | Proje için üretildi |
| `Ui/Frames/button.png` | `ArtSource/textures/gen_ui.py`: çerçeve, 9 dilim | Proje için üretildi |
| `Ui/Frames/disc.png` | `ArtSource/textures/gen_ui.py` (`disc`, T90): beyaz daire; silah yuvalarının kademe noktaları | Proje için üretildi |
| `Ui/Frames/focus.png` | `ArtSource/textures/gen_ui.py` (`focus`, T38): klavye odağının parıltısı, 9 dilim | Proje için üretildi |
| `Ui/Frames/keycap.png` | `ArtSource/textures/gen_ui.py` (`keycap`, T90): A yönünün taş tuş rozeti, 9 dilim | Proje için üretildi |
| `Ui/Frames/medallion.png` | `ArtSource/textures/gen_ui.py` (`medallion`, T90): A yönünün altın halkalı taş madalyonu | Proje için üretildi |
| `Ui/Frames/panel.png` | `ArtSource/textures/gen_ui.py`: çerçeve, 9 dilim | Proje için üretildi |
| `Ui/Frames/rim.png` | `ArtSource/textures/gen_ui.py` (`rim`, T110): yuvanın kenarı beyaz; renklenince silahın kademesi (bronz, gümüş, altın) | Proje için üretildi |
| `Ui/Frames/rule_stone.png` | `ArtSource/textures/gen_ui.py` (`rule_stone`, T90): A yönünün logo altı rün süsü | Proje için üretildi |
| `Ui/Frames/slider_fill.png` | `ArtSource/textures/gen_ui.py`: çerçeve, 9 dilim | Proje için üretildi |
| `Ui/Frames/slider_handle.png` | `ArtSource/textures/gen_ui.py`: çerçeve, 9 dilim | Proje için üretildi |
| `Ui/Frames/slider_track.png` | `ArtSource/textures/gen_ui.py`: çerçeve, 9 dilim | Proje için üretildi |
| `Ui/Frames/slot.png` | `ArtSource/textures/gen_ui.py` (`slot`, T90): A yönünün oyma taş yuvası, 9 dilim | Proje için üretildi |
| `Ui/Frames/tab.png` | `ArtSource/textures/gen_ui.py`: çerçeve, 9 dilim | Proje için üretildi |
| `Ui/Frames/tab_selected.png` | `ArtSource/textures/gen_ui.py`: çerçeve, 9 dilim | Proje için üretildi |
| `Ui/Frames/well.png` | `ArtSource/textures/gen_ui.py` (`well`, T90): A yuvasının çukuru, beyaz; kadranları | Proje için üretildi |
| `Ui/Icons/element_earth.png` | `ArtSource/textures/gen_ui.py` (`icon_earth`): CC0 paketlerde karşılığı yoktu, betikle çizildi | Proje için üretildi |
| `Ui/Icons/element_water.png` | `ArtSource/textures/gen_ui.py` (`icon_water`): CC0 paketlerde karşılığı yoktu, betikle çizildi | Proje için üretildi |
| `Ui/Icons/item_phoenix_rune.png` | `ArtSource/textures/gen_ui.py` (`icon_phoenix_rune`): CC0 paketlerde karşılığı yoktu, betikle çizildi | Proje için üretildi |
| `Ui/Icons/mouse_left.png` | `ArtSource/textures/gen_ui.py` (`icon_mouse`, T90): sol tuşu basılı fare, tuş rozeti için | Proje için üretildi |
| `Ui/Icons/mouse_right.png` | `ArtSource/textures/gen_ui.py` (`icon_mouse`, T90): sağ tuşu basılı fare, tuş rozeti için | Proje için üretildi |
| `Ui/Icons/spell_beam.png` | `ArtSource/textures/gen_ui.py` (`icon_beam`, T90): ışın büyüsü | Proje için üretildi |
| `Ui/Icons/spell_bolt.png` | `ArtSource/textures/gen_ui.py` (`icon_bolt`, T90): mermi büyüsü | Proje için üretildi |
| `Ui/Icons/spell_burst.png` | `ArtSource/textures/gen_ui.py` (`icon_burst`, T90): alan büyüsü | Proje için üretildi |
| `Ui/Icons/weapon_staff.png` | `ArtSource/textures/gen_ui.py` (`icon_staff`): CC0 paketlerde karşılığı yoktu, betikle çizildi | Proje için üretildi |
| `Ui/Icons/element_air.png` | Kenney, *Game Icons Expansion* ([OpenGameArt](https://opengameart.org/content/game-icons-expansion)) `cloud.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/element_fire.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `fire.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/item_gem.png` | Kenney, *Game Icons Expansion* ([OpenGameArt](https://opengameart.org/content/game-icons-expansion)) `diamond.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/item_health_potion.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `flask_full.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/item_mana_potion.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `flask_half.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/stat_agility.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `fastForward.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/stat_luck.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `dice.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/stat_magic.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `exploding.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/stat_strength.png` | Kenney, *Game Icons Expansion* ([OpenGameArt](https://opengameart.org/content/game-icons-expansion)) `fightFist.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/stat_vitality.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `suit_hearts.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_arrow_down.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `arrowDown.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_arrow_left.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `arrowLeft.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_arrow_right.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `arrowRight.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_arrow_up.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `arrowUp.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_back.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `return.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_bag.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `pouch.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_boss.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `crown_a.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_close.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `cross.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_confirm.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `checkmark.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_cooldown.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `hourglass.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_death.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `skull.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_exit.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `exit.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_flag.png` | Kenney, *Game Icons Expansion* ([OpenGameArt](https://opengameart.org/content/game-icons-expansion)) `flag.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_fullscreen.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `larger.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_gamepad.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `gamepad.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_gold.png` | Kenney, *Game Icons Expansion* ([OpenGameArt](https://opengameart.org/content/game-icons-expansion)) `coin.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_home.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `home.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_info.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `information.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_keyboard.png` | Kenney, *Game Icons Expansion* ([OpenGameArt](https://opengameart.org/content/game-icons-expansion)) `keyLarge.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_level.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `structure_gate.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_locked.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `locked.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_menu.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `menuList.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_minus.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `minus.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_mouse.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `mouse.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_multiplayer.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `multiplayer.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_music_off.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `musicOff.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_music_on.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `musicOn.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_party.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `pawns.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_pause.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `pause.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_play.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `right.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_plus.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `plus.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_question.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `question.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_save.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `save.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_settings.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `gear.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_shield.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `shield.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_shop.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `shoppingBasket.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_singleplayer.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `singleplayer.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_sound_off.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `audioOff.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_sound_on.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `audioOn.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_star.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `star.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_target.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `target.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_trophy.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `trophy.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_unlocked.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `unlocked.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/ui_warning.png` | Kenney, *Game Icons* ([OpenGameArt](https://opengameart.org/content/game-icons)) `warning.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/weapon_book.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `book_closed.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/weapon_sword.png` | Kenney, *Board Game Icons* 1.1 ([OpenGameArt](https://opengameart.org/content/board-game-icons)) `sword.png`, 128 px tuvale sığdırıldı | CC0 1.0 |
| `Ui/Icons/Kenney-License.txt` | Kenney *Game Icons* paketinin lisans metni (üç paket de aynı CC0 lisansında) | CC0 1.0 |
| `Ui/Pictures/biome_desert.png` | Oyunun kendi görüntüsü (T109, bölüm seçiminin biyom kartı): `capture.py --campaign --level 3 --tour 4` turunun 0. durağı, HUD'suz kesit, 512x288 | Proje için üretildi |
| `Ui/Pictures/biome_forest.png` | Oyunun kendi görüntüsü (T109, bölüm seçiminin biyom kartı): `capture.py --campaign --level 2 --tour 4` turunun 0. durağı, HUD'suz kesit, 512x288 | Proje için üretildi |
| `Ui/Pictures/biome_highland.png` | Oyunun kendi görüntüsü (T109, bölüm seçiminin biyom kartı): `capture.py --campaign --level 1 --tour 4` turunun 2. durağı, HUD'suz kesit, 512x288 | Proje için üretildi |
| `Ui/Pictures/biome_tundra.png` | Oyunun kendi görüntüsü (T109, bölüm seçiminin biyom kartı): `capture.py --campaign --level 4 --tour 4` turunun 1. durağı, HUD'suz kesit, 512x288 | Proje için üretildi |
| `Ui/Pictures/biome_volcano.png` | Oyunun kendi görüntüsü (T109, bölüm seçiminin biyom kartı): `capture.py --campaign --level 5 --tour 4` turunun 0. durağı, HUD'suz kesit, 512x288 | Proje için üretildi |

Yeniden üretim (repo kökünden):
```
python ArtSource/textures/gen_ui.py --kenney <klasör>   # çerçeveler, projenin ikonları; Kenney ikonları üç paketten
```
`<klasör>` içinde paketler `game-icons/pack.zip`, `expansion/pack.zip`, `board/pack.zip` adıyla durur (yukarıdaki OpenGameArt sayfalarından indirilen zip'ler). `--kenney` verilmezse yalnız çerçeveler ve projenin ikonları yeniden yazılır. Ardından Unity'de `EG/Import UI (fonts, frames, icons)` menüsü ya da `Unity -batchmode -quit -projectPath ElementGuardians -executeMethod EG.EditorTools.UiImport.Run` (`-nographics` olmadan: TMP glifleri GPU'da çizer). Bu adım yazı tiplerinin TMP varlıklarını kurar, metin tablosunun her karakterini ekler, çerçeveleri 9 dilimli sprite, ikonları sprite yapar.

## Zemin dokuları (T55, T61, T63, T65, T67)

Seviyelerin zemini tek parça bir mesh. `EG/Ground` shader'ı üç fotoğraf dokusunu dünya uzayında karıştırır: taban (Yayla'da çim, Orman'da yosun, Çöl'de kum, Tundra'da kar, Yanardağ'da ince kül), toprak (Orman'da yaprak örtüsü, Çöl'de çatlamış kuru toprak, Tundra'da altından ot ve çamur görünen çiğnenmiş kar, Yanardağ'da kara cüruf) ve yol (Yayla'da taşlı yol, Orman'da çakıllı toprak patika, Çöl'de kumtaşı döşeme, Tundra'da ayak izli sıkışmış kar, Yanardağ'da bazalt kaldırım). Dokular Poly Haven'dan (bütün içeriği CC0) 1k çözünürlükte, renk ve OpenGL normal haritası olarak indirildi. Yalnız adları değişti; renk ayarı malzemede (`Resources/Materials/M_<Biyom>_Ground.mat`, `Scripts/Editor/BiomeImport.cs`).

| Dosya (`ElementGuardians/Assets/_Project/Art/` altında) | Kaynak | Lisans |
|---|---|---|
| `Textures/Ground/T_Highland_Grass.jpg`, `Textures/Ground/T_Highland_Grass_N.jpg` | Poly Haven, *Grass Ground* (Charlotte Baglioni), [polyhaven.com/a/grass_ground](https://polyhaven.com/a/grass_ground): `grass_ground_diff_1k.jpg`, `grass_ground_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Highland_Dirt.jpg`, `Textures/Ground/T_Highland_Dirt_N.jpg` | Poly Haven, *Brown Mud Dry* (Rob Tuytel), [polyhaven.com/a/brown_mud_dry](https://polyhaven.com/a/brown_mud_dry): `brown_mud_dry_diff_1k.jpg`, `brown_mud_dry_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Highland_Path.jpg`, `Textures/Ground/T_Highland_Path_N.jpg` | Poly Haven, *Grassy Cobblestone* (Dario Barresi, Charlotte Baglioni), [polyhaven.com/a/grassy_cobblestone](https://polyhaven.com/a/grassy_cobblestone): `grassy_cobblestone_diff_1k.jpg`, `grassy_cobblestone_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Forest_Grass.jpg`, `Textures/Ground/T_Forest_Grass_N.jpg` | Poly Haven, *Forest Leaves 02* (Rob Tuytel), yosunlu orman tabanı, [polyhaven.com/a/forest_leaves_02](https://polyhaven.com/a/forest_leaves_02): `forest_leaves_02_diffuse_1k.jpg`, `forest_leaves_02_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Forest_Dirt.jpg`, `Textures/Ground/T_Forest_Dirt_N.jpg` | Poly Haven, *Forest Leaves 04* (Rob Tuytel), yaprak ve iğne yaprak: dekorun altında ve kenarlarda, [polyhaven.com/a/forest_leaves_04](https://polyhaven.com/a/forest_leaves_04): `forest_leaves_04_diff_1k.jpg`, `forest_leaves_04_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Forest_Path.jpg`, `Textures/Ground/T_Forest_Path_N.jpg` | Poly Haven, *Forest Ground 04* (Rob Tuytel, Rico Cilliers), çakıllı toprak: patika, [polyhaven.com/a/forest_ground_04](https://polyhaven.com/a/forest_ground_04): `forest_ground_04_diff_1k.jpg`, `forest_ground_04_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Desert_Grass.jpg`, `Textures/Ground/T_Desert_Grass_N.jpg` | Poly Haven, *Dense Sand* (Dimitrios Savva), kum: taban, [polyhaven.com/a/dense_sand](https://polyhaven.com/a/dense_sand): `dense_sand_diff_1k.jpg`, `dense_sand_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Desert_Dirt.jpg`, `Textures/Ground/T_Desert_Dirt_N.jpg` | Poly Haven, *Mud Cracked Dry 03* (Dario Barresi, Dimitrios Savva), çatlamış kuru toprak: dekorun altında ve kenarlarda, [polyhaven.com/a/mud_cracked_dry_03](https://polyhaven.com/a/mud_cracked_dry_03): `mud_cracked_dry_03_diff_1k.jpg`, `mud_cracked_dry_03_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Desert_Path.jpg`, `Textures/Ground/T_Desert_Path_N.jpg` | Poly Haven, *Sandstone Blocks 08* (Rob Tuytel), kumtaşı döşeme: yol, [polyhaven.com/a/sandstone_blocks_08](https://polyhaven.com/a/sandstone_blocks_08): `sandstone_blocks_08_diff_1k.jpg`, `sandstone_blocks_08_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Tundra_Grass.jpg`, `Textures/Ground/T_Tundra_Grass_N.jpg` | Poly Haven, *Snow 02* (Rob Tuytel), pürüzsüz kar: taban, [polyhaven.com/a/snow_02](https://polyhaven.com/a/snow_02): `snow_02_diff_1k.jpg`, `snow_02_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Tundra_Dirt.jpg`, `Textures/Ground/T_Tundra_Dirt_N.jpg` | Poly Haven, *Snow 03* (Rob Tuytel), altından ot ve çamur görünen çiğnenmiş kar: dekorun altında, kenarlarda ve yolun çiğnenmiş yerlerinde, [polyhaven.com/a/snow_03](https://polyhaven.com/a/snow_03): `snow_03_diff_1k.jpg`, `snow_03_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Tundra_Path.jpg`, `Textures/Ground/T_Tundra_Path_N.jpg` | Poly Haven, *Snow 01* (Rob Tuytel), ayak izli sıkışmış kar: yol, [polyhaven.com/a/snow_01](https://polyhaven.com/a/snow_01): `snow_01_diff_1k.jpg`, `snow_01_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Volcano_Grass.jpg`, `Textures/Ground/T_Volcano_Grass_N.jpg` | Poly Haven, *Moon Meteor 01* (fotoğraf: Greg Zaal, Rico Cilliers; işleme: Jenelle van Heerden), küçük çukurlu ince gri toz, kül olarak: taban, [polyhaven.com/a/moon_meteor_01](https://polyhaven.com/a/moon_meteor_01): `moon_meteor_01_diff_1k.jpg`, `moon_meteor_01_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Volcano_Dirt.jpg`, `Textures/Ground/T_Volcano_Dirt_N.jpg` | Poly Haven, *Gravel Stones* (Amal Kumar), koyu ince çakıl, cüruf olarak: dekorun altında ve kenarlarda, [polyhaven.com/a/gravel_stones](https://polyhaven.com/a/gravel_stones): `gravel_stones_diff_1k.jpg`, `gravel_stones_nor_gl_1k.jpg` | CC0 1.0 |
| `Textures/Ground/T_Volcano_Path.jpg`, `Textures/Ground/T_Volcano_Path_N.jpg` | Poly Haven, *Grey Stone Path* (Amal Kumar), düzensiz gri taş döşeme, bazalt kaldırım olarak: yol, [polyhaven.com/a/grey_stone_path](https://polyhaven.com/a/grey_stone_path): `grey_stone_path_diff_1k.jpg`, `grey_stone_path_nor_gl_1k.jpg` | CC0 1.0 |
| `Biomes/Highland/GroundMesh.asset` | `Scripts/Editor/LevelMap.cs` (`OnePieceGround`): seviyenin zemin mesh'i ve köşe renkleri (yol, kenar, dekor altı toprak maskeleri) | Proje için üretildi |

Yeniden üretim: `-executeMethod EG.EditorTools.LevelMap.BuildHighland` malzemeyi, doku içe aktarma ayarlarını ve mesh'i yeniden kurar.

## Müzik (T72)

Dokuz parça OpenGameArt'tan. Hepsinin sayfasındaki lisans CC0; Yanardağ'ınkinin sayfası CC0 ile OGA-BY 3.0'ı birlikte sunuyor, CC0 seçildi. `ArtSource/audio/make_music.py` kaynak dosyaları indirir ve her parçayı işler:
- baştaki ve sondaki sessizliği keser (yazarının döngü olarak yaptığı parçalarda kesmez);
- sonunu başının üstüne bindirir, böylece parça boşluksuz ve tıksız döner;
- ses düzeyini eşitler: -18 LUFS, tepe en çok -1 dBTP;
- Ogg Vorbis yazar, yazdığı dosyayı yeniden çözüp uzunluğunu, düzeyini ve döngü dikişini denetler.

Zafer ve yenilgi sonu olan parçalar; sonuç ekranında bir kez çalar (`Audio.Loops`). Unity müziği diskten akışla çalar (`Scripts/Editor/AudioImport.cs`).

| Dosya (`ElementGuardians/Assets/_Project/` altında) | Kaynak | Lisans |
|---|---|---|
| `Resources/Audio/Music/menu.ogg` | RandomMind, *Medieval: The Old Tower Inn* ([OpenGameArt](https://opengameart.org/content/medieval-the-old-tower-inn)): `Loop_The_Old_Tower_Inn.wav`, yazarın döngü sürümü; dikişindeki tık 10 ms'lik bir geçişle giderildi | CC0 1.0 |
| `Resources/Audio/Music/highland.ogg` | pauliuw, *The Field Of Dreams* ([OpenGameArt](https://opengameart.org/content/the-field-of-dreams)): `the_field_of_dreams.mp3`; son akorun 3 s'lik çınlaması başa bindirildi | CC0 1.0 |
| `Resources/Audio/Music/forest.ogg` | The Cynic Project (cynicmusic, pixelsphere.org), *Dark Forest Theme* ([OpenGameArt](https://opengameart.org/content/dark-forest-theme)): `GameMusic_ForestTheme_24_0.mp3`; son 1 s başa bindirildi | CC0 1.0 |
| `Resources/Audio/Music/desert.ogg` | yd, *Desert theme* ([OpenGameArt](https://opengameart.org/content/desert-theme)): `caravan.ogg.ogg`; son 1,5 s başın yavaş girişine bindirildi | CC0 1.0 |
| `Resources/Audio/Music/tundra.ogg` | Kistol, *Snowfall* ([OpenGameArt](https://opengameart.org/content/snowfall)): `Snowfall (Looped ver.)_0.ogg`, yazarın döngü sürümü, olduğu gibi | CC0 1.0 |
| `Resources/Audio/Music/volcano.ogg` | HaelDB, *Cave Theme* ([OpenGameArt](https://opengameart.org/content/cave-theme)): `cave themeb4.ogg`; 8 s'lik kapanışı başın yavaş açılışına bindirildi | CC0 1.0 |
| `Resources/Audio/Music/boss.ogg` | Juhani Junkala (SubspaceAudio), *Boss Battle Music* ([OpenGameArt](https://opengameart.org/content/boss-battle-music)): `Juhani Junkala - Epic Boss Battle [Seamlessly Looping].wav`, yazarın döngüsü, olduğu gibi | CC0 1.0 |
| `Resources/Audio/Music/victory.ogg` | RandomMind, *Medieval: Victory Theme* ([OpenGameArt](https://opengameart.org/content/medieval-victory-theme)): `victory.wav`; bir kez çalar | CC0 1.0 |
| `Resources/Audio/Music/defeat.ogg` | RandomMind, *Medieval: Defeat Theme* ([OpenGameArt](https://opengameart.org/content/medieval-defeat-theme)): `defeat.wav`; bir kez çalar | CC0 1.0 |

Yeniden üretim (repo kökünden; ffmpeg ve numpy gerekir):
```
python ArtSource/audio/make_music.py [--src <klasör>]   # kaynaklar <klasör>e indirilir (varsayılan Build/MusicSource)
```
Unity dosyaları bir sonraki açılışta içe aktarır.

## Ses efektleri (T73)

Yirmi bir efekt dört CC0 paketten; dördü de OpenGameArt'ta, sayfalarındaki lisans CC0. *150 Combat Sound Effects* başka yazarların CC0 seslerinin derlemesi: dosya adının sonundaki `_s01`…`_s09` eki, paketin `LICENSES.txt` dosyasında sesin asıl kaynağını (yazar, sayfa, CC0) gösteriyor; aşağıda asıl yazar yazılı. `ArtSource/audio/make_sfx.py` paketleri indirir ve her sesi işler:
- tek kanala indirir, baştaki ve sondaki sessizliği keser;
- uzun sesi kısar (büyüler en çok 0,9 s, diğerleri 2 s), kesilen yerde sesi söndürür;
- en yüksek 100 ms'sini -12 dBFS'e getirir (tepe en çok -1 dBFS); karışımı `Sfx.Table`'daki düzeyler belirler;
- Ogg Vorbis yazar, yazdığı dosyayı yeniden okuyup uzunluğunu, düzeyini ve tepesini denetler.

Unity efektleri yüklerken belleğe açar (`Scripts/Editor/AudioImport.cs`).

| Dosya (`ElementGuardians/Assets/_Project/` altında) | Kaynak | Lisans |
|---|---|---|
| `Resources/Audio/Sfx/cast_fire.ogg` | lentikula, *Basic Spell Impacts* (untamedpixels'in derlemesi *150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `Fire Spell Impact 4_s06.wav`; 0,9 s'de kısıldı | CC0 1.0 |
| `Resources/Audio/Sfx/cast_water.ogg` | lentikula, *Basic Spell Impacts* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `Water Spell Impact 4_s06.wav`; 0,9 s'de kısıldı | CC0 1.0 |
| `Resources/Audio/Sfx/cast_earth.ogg` | lentikula, *Druid Spell Impacts* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `Earth Spell Impact 2_s07.wav`; 0,9 s'de kısıldı | CC0 1.0 |
| `Resources/Audio/Sfx/cast_air.ogg` | lentikula, *Druid Spell Impacts* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `Wind Spell Impact 5_s07.wav`; 0,9 s'de kısıldı | CC0 1.0 |
| `Resources/Audio/Sfx/clash.ogg` | Cosmo Myzrail Gorynych (CoMiGo), *Bleeps and Bloops* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `BlastImpact_02_s01.wav` | CC0 1.0 |
| `Resources/Audio/Sfx/dash.ogg` | artisticdude, *RPG Sound Pack* ([OpenGameArt](https://opengameart.org/content/rpg-sound-pack)): `battle/swing.wav` | CC0 1.0 |
| `Resources/Audio/Sfx/hit_enemy.ogg` | Kenney, *Impact Sounds* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `impact_punch_medium_000` | CC0 1.0 |
| `Resources/Audio/Sfx/hit_player.ogg` | Kenney, *Impact Sounds* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `impact_punch_heavy_002` | CC0 1.0 |
| `Resources/Audio/Sfx/telegraph.ogg` | Kronbits, *200 Free SFX* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `Retro Charge StereoUP 12_s05.wav` | CC0 1.0 |
| `Resources/Audio/Sfx/boss_attack.ogg` | Kenney, *Sci-fi Sounds* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `low_frequency_explosion_001` | CC0 1.0 |
| `Resources/Audio/Sfx/phase.ogg` | rubberduck, *80 CC0 RPG SFX* ([OpenGameArt](https://opengameart.org/content/80-cc0-rpg-sfx)): `creature_roar_03.ogg` | CC0 1.0 |
| `Resources/Audio/Sfx/death.ogg` | rubberduck, *80 CC0 RPG SFX* ([OpenGameArt](https://opengameart.org/content/80-cc0-rpg-sfx)): `creature_die_01.ogg` | CC0 1.0 |
| `Resources/Audio/Sfx/victory.ogg` | Kenney, *Music Jingles* ([OpenGameArt](https://opengameart.org/content/85-short-music-jingles)): `jingles_PIZZA10.ogg` (yükselen dört nota) | CC0 1.0 |
| `Resources/Audio/Sfx/defeat.ogg` | Kenney, *Music Jingles* ([OpenGameArt](https://opengameart.org/content/85-short-music-jingles)): `jingles_PIZZA11.ogg` (inen dört nota) | CC0 1.0 |
| `Resources/Audio/Sfx/level_up.ogg` | lentikula, *Healing Spell Impacts* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `Healing Spell Impact 10_s08.wav` | CC0 1.0 |
| `Resources/Audio/Sfx/chest.ogg` | rubberduck, *80 CC0 RPG SFX* ([OpenGameArt](https://opengameart.org/content/80-cc0-rpg-sfx)): `item_coins_02.ogg` | CC0 1.0 |
| `Resources/Audio/Sfx/break.ogg` | rubberduck, *80 CC0 RPG SFX* ([OpenGameArt](https://opengameart.org/content/80-cc0-rpg-sfx)): `stones_02.ogg` | CC0 1.0 |
| `Resources/Audio/Sfx/revive.ogg` | lentikula, *Healing Spell Impacts* (*150 Combat Sound Effects* ([OpenGameArt](https://opengameart.org/content/150-combat-sound-effects))): `Healing Spell Impact 1_s08.wav`; 2 s'de kısıldı | CC0 1.0 |
| `Resources/Audio/Sfx/ui.ogg` | artisticdude, *RPG Sound Pack* ([OpenGameArt](https://opengameart.org/content/rpg-sound-pack)): `interface/interface1.wav` | CC0 1.0 |
| `Resources/Audio/Sfx/buy.ogg` | artisticdude, *RPG Sound Pack* ([OpenGameArt](https://opengameart.org/content/rpg-sound-pack)): `inventory/coin.wav` | CC0 1.0 |
| `Resources/Audio/Sfx/equip.ogg` | artisticdude, *RPG Sound Pack* ([OpenGameArt](https://opengameart.org/content/rpg-sound-pack)): `inventory/armor-light.wav` | CC0 1.0 |

Yeniden üretim (repo kökünden; ffmpeg ve numpy gerekir):
```
python ArtSource/audio/make_sfx.py [--src <klasör>]   # paketler <klasör>e indirilir (varsayılan Build/SfxSource)
```
Unity dosyaları bir sonraki açılışta içe aktarır.

## Emeği Geçenler ekranı (T47)

Oyundaki **Emeği Geçenler** ekranının tek kaynağı aşağıdaki tablodur. `EG/Build credits` menüsü (ya da `-executeMethod EG.EditorTools.CreditsBuild.Run`) tabloyu ve son sütunda adı geçen lisans dosyalarını okur, `ElementGuardians/Assets/_Project/Resources/credits.json` dosyasını yazar. `StringsTests` bu dosyanın tabloyla aynı olduğunu denetler.

- **Bölüm:** ekrandaki başlığın metin tablosundaki anahtarı (`Scripts/Client/Ui/Strings.cs`, Türkçe ve İngilizce).
- **Ad:** olduğu gibi gösterilir.
- **Lisans metni:** bu dosyanın (repo kökünden) metni ekranın sonunda tam olarak yer alır.

Tabloyu ya da bir lisans dosyasını değiştirdikten sonra `EG/Build credits` çalıştırılır. Metne yeni bir harf girdiyse ardından `EG/Import UI` çalıştırılır; bu adım harfi yazı tiplerine ekler.

| Bölüm | Ad | Lisans metni |
|---|---|---|
| `credits.team` | Enes Utku Selbes | |
| `credits.team` | Enes Emin Özbilgin | |
| `credits.advisor` | Dr. Öğr. Üyesi Göksel Biricik | |
| `credits.school` | Yıldız Teknik Üniversitesi · Bilgisayar Mühendisliği Bölümü | |
| `credits.fonts` | Cinzel · The Cinzel Project Authors · SIL Open Font License 1.1 | `ElementGuardians/Assets/_Project/Art/Fonts/Cinzel/OFL.txt` |
| `credits.fonts` | Fira Sans · The Mozilla Foundation, Telefonica S.A. · SIL Open Font License 1.1 | `ElementGuardians/Assets/_Project/Art/Fonts/FiraSans/OFL.txt` |
| `credits.fonts` | Liberation Sans · Google Corporation, Red Hat, Inc. · SIL Open Font License 1.1 | `ElementGuardians/Assets/TextMesh Pro/Fonts/LiberationSans - OFL.txt` |
| `credits.textures` | Poly Haven (polyhaven.com) · Amal Kumar, Charlotte Baglioni, Dario Barresi, Dimitrios Savva, Greg Zaal, Jenelle van Heerden, Rico Cilliers, Rob Tuytel · CC0 1.0 | |
| `credits.icons` | Kenney (www.kenney.nl) · Game Icons, Game Icons Expansion, Board Game Icons · CC0 1.0 | `ElementGuardians/Assets/_Project/Art/Ui/Icons/Kenney-License.txt` |
| `credits.music` | Medieval: The Old Tower Inn · RandomMind · CC0 1.0 | |
| `credits.music` | The Field Of Dreams · pauliuw · CC0 1.0 | |
| `credits.music` | Dark Forest Theme · The Cynic Project (pixelsphere.org) · CC0 1.0 | |
| `credits.music` | Desert theme · yd · CC0 1.0 | |
| `credits.music` | Snowfall · Kistol · CC0 1.0 | |
| `credits.music` | Cave Theme · HaelDB · CC0 1.0 | |
| `credits.music` | Boss Battle Music · Juhani Junkala (SubspaceAudio) · CC0 1.0 | |
| `credits.music` | Medieval: Victory Theme · RandomMind · CC0 1.0 | |
| `credits.music` | Medieval: Defeat Theme · RandomMind · CC0 1.0 | |
| `credits.sfx` | 150 Combat Sound Effects · untamedpixels; lentikula, Kenney, Cosmo Myzrail Gorynych (CoMiGo), Kronbits · CC0 1.0 | |
| `credits.sfx` | 80 CC0 RPG SFX · rubberduck · CC0 1.0 | |
| `credits.sfx` | RPG Sound Pack · artisticdude · CC0 1.0 | |
| `credits.sfx` | Music Jingles · Kenney (www.kenney.nl) · CC0 1.0 | |
| `credits.software` | Unity 6.3 LTS · Unity Technologies | |
| `credits.software` | FishNet 4.7.3R · FirstGearGames · FishNet License | `ElementGuardians/Assets/FishNet/LICENSE.txt` |

## Paketteki motor ve kütüphane dosyaları (T82)

Sürüm paketindeki (`python Tools/package.py`) oyun klasöründe bu projenin üretmediği her dosya. İlk sütun oyun klasörüne göre dosya kalıplarıdır; `package.py` paketteki her dosyanın ya projenin kendi çıktısı (exe, sahneler ve varlıklar, `EG.*.dll`) ya da bu tablodaki bir kalıba uyduğunu denetler, uymayan varsa paketi yapmaz. Lisans metinleri paketin `LICENSES/` klasöründe.

| Dosyalar | Kaynak | Lisans |
|---|---|---|
| `UnityPlayer.dll`, `UnityCrashHandler64.exe`, `MonoBleedingEdge/*`, `ElementGuardians_Data/Resources/unity*`, `ElementGuardians_Data/Managed/UnityEngine*.dll`, `ElementGuardians_Data/Managed/Unity.*.dll`, `ElementGuardians_Data/Plugins/*/lib_burst_generated.dll` | Unity 6000.3.25f1 Windows oyuncusu ve paketleri (motor, Mono çalışma zamanı, Burst, URP, Input System, TextMesh Pro, Inference Engine); Burst dosyası projenin kodundan derlenir | Unity Hizmet Koşulları; paketler Unity Companion License |
| `D3D12/*`, `DirectML.dll` | Microsoft Direct3D 12 Agility ve DirectML yeniden dağıtılabilir dosyaları; Unity oyuncusuyla gelir | Microsoft yeniden dağıtım koşulları, Unity Hizmet Koşulları altında |
| `ElementGuardians_Data/Managed/System*.dll`, `ElementGuardians_Data/Managed/mscorlib.dll`, `ElementGuardians_Data/Managed/netstandard.dll`, `ElementGuardians_Data/Managed/Mono.Security.dll` | Mono sınıf kitaplıkları; Unity oyuncusuyla gelir | MIT (Mono), Unity Hizmet Koşulları altında dağıtılır |
| `ElementGuardians_Data/Plugins/*/AppUINativePlugin.dll` | Unity App UI (`com.unity.dt.app-ui`) | Unity Companion License |
| `ElementGuardians_Data/Managed/FishNet*.dll`, `ElementGuardians_Data/Managed/GameKit.Dependencies.dll`, `ElementGuardians_Data/Managed/SynapseSocket.dll`, `FishNet.SDK.Id` | FishNet 4.7.3R (FirstGearGames) | FishNet License, `LICENSES/FishNet-LICENSE.txt` |
| `ElementGuardians_Data/Managed/Newtonsoft.Json.dll` | Newtonsoft.Json (`com.unity.nuget.newtonsoft-json`) | MIT, `LICENSES/Newtonsoft.Json-LICENSE.md` |

Yazı tipleri (Cinzel, Fira Sans, Liberation Sans) oyunun varlık dosyalarına gömülüdür; OFL metinleri `LICENSES/` altında. CC0 sesler ve ikonlar yukarıdaki tablolarda.
