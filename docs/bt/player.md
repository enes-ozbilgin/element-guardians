# AI oyuncu ağacı

`AllyTrees.Build` kurar. Müttefik kipinde arkadaşını izler; lider kipinde (`-autoplay`, `CampaignSim`) level'ı kendisi yürür. İki kip aynı ağaçtır.

```mermaid
flowchart TD
  n0["Sequence ally"]
  n0 --> n1{{"Always potion (Success)"}}
  n1 --> n2["Sequence drink"]
  n2 --> n3(["Condition low"])
  n2 --> n4("Action drink")
  n0 --> n5("Action count attacks")
  n0 --> n6("Action weapon")
  n0 --> n7("Action aim")
  n0 --> n8("Action trigger")
  n0 --> n9["ReactiveSelector act"]
  n9 --> n10["Sequence ring"]
  n10 --> n11(["Condition ring arriving"])
  n10 --> n12("Action dash through")
  n9 --> n13["Sequence flee"]
  n13 --> n14(["Condition in danger"])
  n13 --> n15("Action step out")
  n9 --> n16["Sequence revive"]
  n16 --> n17(["Condition partner down"])
  n16 --> n18("Action stand by")
  n9 --> n19["Sequence level"]
  n19 --> n20(["Condition on a level"])
  n19 --> n21("Action hold fire")
  n19 --> n22["Selector walk"]
  n22 --> n23["Sequence shop"]
  n23 --> n24(["Condition at the altar"])
  n23 --> n25("Action restock")
  n22 --> n26["Sequence lead"]
  n26 --> n27(["Condition leading"])
  n26 --> n28("Action route")
  n22 --> n29(["Condition alone"])
  n22 --> n30["Sequence close"]
  n30 --> n31(["Condition partner near"])
  n30 --> n32("Action wait")
  n22 --> n33("Action path")
  n9 --> n34["Sequence support"]
  n34 --> n35(["Condition partner hurt"])
  n34 --> n36("Action heal or shield")
  n9 --> n37["Sequence follow"]
  n37 --> n38(["Condition partner far"])
  n37 --> n39("Action catch up")
  n9 --> n40("Action fight")
```

Kutu: Selector ve Sequence (bellekli: süren çocuk bir sonraki tick'te kaldığı yerden devam eder) ile ReactiveSelector (her tick ilk çocuktan yeniden bakar); altıgen: dekoratör; hap: koşul; yuvarlak köşe: eylem ve bekleme (30 tick = 1 sn). Bu sayfayı `BtDocs.Export` ağacın kodundan üretir; elle düzenlenmez.
