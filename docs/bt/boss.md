# Boss 1–4 ağacı

`BtChooser` kurar; boss her saldırı seçiminde bir kez işletir. Eşikler her boss'un verisindendir: `MeleeCue`, `FarCue`, `ProjectileCue`, `BeamCue`.

```mermaid
flowchart TD
  n0["Selector bt"]
  n0 --> n1["Selector counter"]
  n1 --> n2["Sequence melee"]
  n2 --> n3(["Condition melee heavy"])
  n2 --> n4("Action quake wave")
  n1 --> n5["Sequence ranged"]
  n5 --> n6{{"Inverter not melee"}}
  n6 --> n7(["Condition melee heavy"])
  n5 --> n8["Selector answer"]
  n8 --> n9["Sequence far"]
  n9 --> n10(["Condition players far"])
  n9 --> n11("Action vortex")
  n8 --> n12["Sequence projectiles"]
  n12 --> n13(["Condition projectile heavy"])
  n12 --> n14("Action mirror")
  n8 --> n15["Sequence beams"]
  n15 --> n16(["Condition beam heavy"])
  n15 --> n17("Action prism")
  n0 --> n18("Action own attacks")
```

Kutu: Selector ve Sequence (bellekli: süren çocuk bir sonraki tick'te kaldığı yerden devam eder) ile ReactiveSelector (her tick ilk çocuktan yeniden bakar); altıgen: dekoratör; hap: koşul; yuvarlak köşe: eylem ve bekleme (30 tick = 1 sn). Bu sayfayı `BtDocs.Export` ağacın kodundan üretir; elle düzenlenmez.
