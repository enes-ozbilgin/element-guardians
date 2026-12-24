# İki bilgisayar kontrol listesi (AC-P7, AC-OJ5)

İki kişi, iki ayrı Windows bilgisayarında: **A** ilk turda oyunu kurar, **B** katılır; ikinci turda roller değişir. 1–13. adımlarda iki bilgisayar aynı yerel ağda (ya da bir sanal LAN'da: Radmin VPN, Tailscale, ZeroTier); 14–15. adımlar iki ayrı evden, internetten (playit.gg tüneli; `OKU-BENI.txt`, "İnternetten oynamak"). İkisi de aynı zip'i kullanır: `ElementGuardians-v1.2.1-win64.zip`. Her adımda görüleni sondaki tabloya yazın. Bir adım beklenenden farklıysa ekran görüntüsü alın (Win + Shift + S) ve `%USERPROFILE%\AppData\LocalLow\EnesOzbilgin\ElementGuardians\logs` klasörünü saklayın.

1. A ve B: zip'i Releases sayfasından indirip herhangi bir klasöre açar. Beklenen: `ElementGuardians\ElementGuardians.exe`, `OKU-BENI.txt` ve `LICENSES\` görünür; kurulum ya da yönetici hakkı istenmez.
2. A ve B: `ElementGuardians.exe`'ye çift tıklar (SmartScreen çıkarsa "Daha fazla bilgi" → "Yine de çalıştır"). Beklenen: ana menü ekranı doldurarak açılır, sağ altta "Sürüm 1.2.1" yazar.
3. B: oyuncu adı yazar, **Tek oyunculu** → **Başla**, elementini seçip **Hazır**, 1. bölümü seçer; bir karşılaşmadan sonra Esc → ana menüye döner. Beklenen: AI müttefikle level başlar, müttefik izler ve savaşır; ana menüye hatasız dönülür.
4. A: oyuncu adı yazar, **Çok oyunculu** → **Oyun kur**. Beklenen: lobi açılır ve arkadaşın bağlanacağı adres görünür (ör. `192.168.1.20:7770`); Windows Güvenlik Duvarı sorarsa "İzin ver" (özel ağ), ekranda güvenlik duvarı uyarısı çıkarsa "İzin ekle".
5. B: **Çok oyunculu** → **Oyuna katıl**, A'nın ekranındaki adresi yazar → **Bağlan**. Beklenen: B lobiye girer, iki ekranda da iki oyuncu görünür. Bağlanamazsa `OKU-BENI.txt` "Sorun giderme".
6. A ve B: elementini seçip **Hazır**; biri 1. Rüzgârlı Yayla'yı seçer. Beklenen: 3 saniyelik geri sayım, iki oyuncu birlikte Yayla'da.
7. A ve B: F3'e basar. Beklenen: köşede RTT, indirme, sunucu tick süresi ve FPS görünür; iki bilgisayarın RTT ve FPS değerlerini tabloya yazın.
8. Birlikte yol boyunca ilerleyip NPC karşılaşmalarını temizler. Beklenen: iki karakter de öteki ekranda akıcı hareket eder; ışınlanma, takılma ya da kendi karakterinde geri sıçrama olmaz (görüleni yazın).
9. Kırılabilir bir kayanın arkasındaki sandığa gidip E ile açar. Beklenen: sandık iki ekranda da açılır, kazanılan altın ve eşya yazısı görünür.
10. Market Sunağında E ile dükkânı açar, ikisi de birer şey satın alır. Beklenen: altın düşer, alınan eşya envanterde (I) görünür.
11. Boss arenasına girip Fırtına Monoliti'ni yener; bu sırada bir kez Space ile işaretten kaçar. Beklenen: saldırılar yeşil, parlak kenarlı işaretlerle önceden görünür; boss ölünce iki ekranda da zafer ekranı ve 2. bölüm açılır.
12. A oyunu kapatır (pencereyi kapatarak). Beklenen: B'nin ekranında oyunu kuranın ayrıldığını söyleyen mesaj çıkar; A'nın Görev Yöneticisi'nde `ElementGuardians` süreci kalmaz.
13. Roller değişir: B **Oyun kur**, A **Oyuna katıl**; 5–8. adımlar yeniden. Beklenen: A bağlanır, ikisi birlikte bir level'da savaşır; RTT ve FPS'yi bu tur için de yazın.
14. A, kendi evinde: `OKU-BENI.txt`'nin "İnternetten oynamak" adımlarıyla playit tünelini kurar (UDP, port 7770), **Oyun kur**'a basar ve tünelin adresini B'ye gönderir. Beklenen: playit'te tünel "Forwards to this computer, port 7770" yazar; lobi açılır.
15. B, başka bir evde: **Çok oyunculu** → **Oyuna katıl**, A'nın playit adresini yazar → **Bağlan**; ikisi de **Hazır**, Yayla'yı boss'a kadar birlikte oynarlar ve F3'teki RTT'yi okurlar. Beklenen: B birkaç saniyede lobiye girer; iki tarafta da RTT en çok 100 ms, kopma yok (AC-OJ5); RTT'leri tabloya yazın.

## Sonuçlar

| Adım | Tur 1 (A kurar) | Tur 2 (B kurar) | Not |
|---|---|---|---|
| 1–3 |  | — |  |
| 4–6 |  |  |  |
| 7: RTT / FPS (A, B) |  |  |  |
| 8–11 |  | — |  |
| 12 |  | — |  |
| 13 | — |  |  |
| 14–15 (internetten): RTT (A, B), kopma |  | — |  |

Bilgisayarlar (işlemci, ekran kartı, RAM, Windows sürümü), ağ (kablolu / kablosuz; 1–13 aynı ağ ya da sanal LAN, 14–15 iki evin internet bağlantısı) ve genel gözlemler:

- A:
- B:
- Ağ:
- Gözlemler:
