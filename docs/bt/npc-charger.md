# NPC ağacı: charger

`NpcTrees.Build` kurar. Bekleme süreleri NPC'nin verisinden gelir; örnek veri: `npc.rune_ram`. `Tag` dalı sürerken NPC'nin durumunu (`NpcState`) yazar.

```mermaid
flowchart TD
  n0["Selector charger"]
  n0 --> n1["Sequence look"]
  n1 --> n2(["Condition no target"])
  n1 --> n3("Action nearest player")
  n0 --> n4["Sequence leash"]
  n4 --> n5(["Condition past leash"])
  n4 --> n6("Action let go")
  n4 --> n7{{"Tag Return"}}
  n7 --> n8["Sequence walk back"]
  n8 --> n9("Wait turn (1 ticks)")
  n8 --> n10("Action walk home")
  n0 --> n11["Sequence lost"]
  n11 --> n12(["Condition target down"])
  n11 --> n13("Action nearest player")
  n0 --> n14["Sequence attack"]
  n14 --> n15(["Condition in range"])
  n14 --> n16("Action announce")
  n14 --> n17{{"Tag Windup"}}
  n17 --> n18("Wait wait (16 ticks)")
  n14 --> n19("Action brace")
  n14 --> n20{{"Tag Attack"}}
  n20 --> n21["Sequence charge"]
  n21 --> n22("Wait set (1 ticks)")
  n21 --> n23("Action run")
  n14 --> n24["Selector after"]
  n24 --> n25["Sequence stun"]
  n25 --> n26(["Condition blocked"])
  n25 --> n27{{"Tag Stunned"}}
  n27 --> n28("Wait wait (45 ticks)")
  n24 --> n29{{"Tag Recovery"}}
  n29 --> n30("Wait wait (30 ticks)")
  n0 --> n31("Action chase")
```

Kutu: Selector ve Sequence (bellekli: süren çocuk bir sonraki tick'te kaldığı yerden devam eder) ile ReactiveSelector (her tick ilk çocuktan yeniden bakar); altıgen: dekoratör; hap: koşul; yuvarlak köşe: eylem ve bekleme (30 tick = 1 sn). Bu sayfayı `BtDocs.Export` ağacın kodundan üretir; elle düzenlenmez.
