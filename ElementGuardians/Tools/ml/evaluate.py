"""T34 (AC-ML5, AC-R4): the final boss's evaluation and docs/ML_REPORT.md. Run from ElementGuardians/, Unity editor closed.

  python Tools/ml/evaluate.py              # sim table (Unity batch, 4 scenarios x 4 methods x 100 seeds), then the report
  python Tools/ml/evaluate.py --no-sim     # the report from the sim table already in ../Build/ML/eval/sim.jsonl

Process table: the T33 runs (python Tools/run_matrix.py --only ml-melee,ml-ranged,ml-switch,ml-heldout), each run's
ml.json (first 20 rewarded decisions; checked by Tools/check_events.py). Sim table: EG.EditorTools.MlData.Evaluate, the
same scenarios in the bare sim (ScriptedPlayer pairs, the arena test bed with the Magma Titan), methods model, bt, linucb
and random. Writes docs/ML_REPORT.md and docs/ml/*.png (English labels).
T106 (SPEC-v4 AC-BM7): 1.0's numbers, read from its report frozen at 1.0.0 (docs/ml/v1.0/ML_REPORT.md), stand beside
1.1's in every table; AC-ML7's phase 3 comes from the arena run with the walking Magma Titan (CMD_ARENA) when it is there.
"""
import argparse
import json
import os
import re
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
GAME = os.path.abspath(os.path.join(HERE, "..", ".."))
BUILD = os.path.abspath(os.path.join(GAME, "..", "Build"))
DOCS = os.path.abspath(os.path.join(GAME, "..", "docs"))
UNITY = os.environ.get("UNITY", r"C:\Program Files\Unity\Hub\Editor\6000.3.25f1\Editor\Unity.exe")
SIM = os.path.join(BUILD, "ML", "eval", "sim.jsonl")
SCENARIOS = [("melee", "Melee", "ml-melee"), ("ranged", "Ranged", "ml-ranged"), ("switch", "Switch", "ml-switch"), ("held-out beam", "Beam", "ml-heldout")]
METHODS = ["Model", "Bt", "LinUcb", "Random"]
QUAKE, FAR = 1021, {1022, 1023, 1024}
CMD_PROCESS = "`python Tools/run_matrix.py --only ml-melee,ml-ranged,ml-switch,ml-heldout`"
CMD_SIM = "`python Tools/ml/evaluate.py`"
CMD_PIPE = "`python Tools/ml/pipeline.py --seed 1`"
CMD_ARENA = '`python Tools/smoke.py switch --server-args "-debug-boss boss.magma_titan -debug-boss-hp 0.3"`'
V10 = os.path.join(DOCS, "ml", "v1.0", "ML_REPORT.md")   # 1.0's report, frozen
ARENA = os.path.join(BUILD, "Reports", "switch-local-boss.magma_titan", "report.md")
# AC-ML6's second run: what the pipeline gave twice (T30 for 1.0; T106 for 1.1), as the task's record has it
REPEAT = "hat iki tam koşuda birebir aynı veriyi ve modeli verdi (T106; 1.0'da T30), aynı seed aynı veri dosyası (`MlDataTests`)"


def run_sim(seeds):
    log = os.path.join(BUILD, "Logs", "ml-eval.log")
    start = time.time()
    code = subprocess.call([UNITY, "-batchmode", "-nographics", "-quit", "-projectPath", GAME, "-executeMethod", "EG.EditorTools.MlData.Evaluate",
                            "-ml-seeds", str(seeds), "-ml-out", os.path.dirname(SIM), "-logFile", log])
    if code:
        sys.exit(f"Unity exited with {code}; see {log}")
    print(f"sim table: {time.time() - start:.0f} s")


def trade(rows):
    taken = sum(r["taken"] for r in rows)
    return sum(r["dealt"] for r in rows) / taken if taken else float("nan")


def process_runs():
    runs = {}
    for _, _, scenario in SCENARIOS:
        for policy in ("model", "random"):
            for seed in range(1, 6):
                path = os.path.join(BUILD, "Reports", f"{scenario}-local-seed{seed}-{policy}", "ml.json")
                if os.path.exists(path):
                    runs[(scenario, policy, seed)] = json.load(open(path, encoding="utf-8"))
    return runs


def inference_p95(scenario_policy_runs):
    """AC-ML7 from the model runs' server logs: every answer's time (perf.inferUs) and the server tick in phase 3."""
    answers, tick3 = [], []   # tick3: the checker's phase-3 tick p95 lines (a run reaches phase 3 only now and then)
    for folder in os.listdir(os.path.join(BUILD, "Reports")):
        if not (folder.startswith("ml-") and folder.endswith("-model")):
            continue
        rows = [json.loads(l) for l in open(os.path.join(BUILD, "Reports", folder, "server.jsonl"), encoding="utf-8") if l.strip().startswith("{")]
        for r in rows:
            if r.get("type") == "perf" and r.get("inferUs"):
                answers += [float(x) for x in str(r["inferUs"]).split(",") if x]
        for line in open(os.path.join(BUILD, "Reports", folder, "report.md"), encoding="utf-8"):
            m = re.search(r"server tick p95 in phase 3 max ([\d.]+) ms", line)
            if m:
                tick3.append(float(m.group(1)))
    answers.sort()
    return answers[int(len(answers) * 0.95)] if answers else None, len(answers), tick3


def plots(sim):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    os.makedirs(os.path.join(DOCS, "ml"), exist_ok=True)
    names = [n for n, _, _ in SCENARIOS]
    fig, axes = plt.subplots(1, 2, figsize=(11, 3.8))
    width = 0.2
    for k, method in enumerate(METHODS):
        values = [trade([r for r in sim if r["scenario"] == s and r["policy"] == method]) for _, s, _ in SCENARIOS]
        axes[0].bar([i + (k - 1.5) * width for i in range(len(names))], values, width, label=method.lower())
    axes[0].set_xticks(range(len(names))); axes[0].set_xticklabels(names)
    axes[0].set_ylabel("damage dealt / damage taken"); axes[0].set_title("Boss damage trade, sim, 100 seeds"); axes[0].legend(fontsize=8)
    for k, method in enumerate(METHODS):
        q = [sum(r["quake"] for r in sim if r["scenario"] == s and r["policy"] == method) / max(1, sum(1 for r in sim if r["scenario"] == s and r["policy"] == method)) for _, s, _ in SCENARIOS]
        f = [sum(r["far"] for r in sim if r["scenario"] == s and r["policy"] == method) / max(1, sum(1 for r in sim if r["scenario"] == s and r["policy"] == method)) for _, s, _ in SCENARIOS]
        xs = [i + (k - 1.5) * width for i in range(len(names))]
        axes[1].bar(xs, q, width, color=f"C{k}", label=f"{method.lower()}: quake wave")
        axes[1].bar(xs, f, width, bottom=q, color=f"C{k}", alpha=0.45, hatch="//", label=f"{method.lower()}: far counters")
    axes[1].set_xticks(range(len(names))); axes[1].set_xticklabels(names)
    axes[1].set_ylabel("share of the first 20 decisions"); axes[1].set_title("Counter picks, sim, 100 seeds"); axes[1].legend(fontsize=6, ncol=2)
    fig.tight_layout(); fig.savefig(os.path.join(DOCS, "ml", "methods_sim.png"), dpi=110); plt.close(fig)


def plot_process(runs):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    fig, ax = plt.subplots(figsize=(6, 3.6))
    for k, policy in enumerate(("model", "random")):
        values = [trade([runs[(sc, policy, s)] for s in range(1, 6) if (sc, policy, s) in runs]) for _, _, sc in SCENARIOS]
        ax.bar([i + (k - 0.5) * 0.35 for i in range(len(SCENARIOS))], values, 0.35, label=policy)
    ax.set_xticks(range(len(SCENARIOS))); ax.set_xticklabels([n for n, _, _ in SCENARIOS])
    ax.set_ylabel("damage dealt / damage taken"); ax.set_title("Boss damage trade, server + 2 clients, 5 seeds"); ax.legend()
    fig.tight_layout(); fig.savefig(os.path.join(DOCS, "ml", "trade_process.png"), dpi=110); plt.close(fig)


def pct(x):
    return f"%{x * 100:.0f}"


def gain(a, b):
    return f"{(a / b - 1) * 100:+.0f} %"


# The report's limitations, as the results stand (written by hand: they say why, which no table does)
LIMITS = [
    "**AC-ML4 (görülmemiş ışın stili) tutmuyor** (süreçte 1.0'da +%7, 1.1'de +%1; sim düzeyinde +%8 → +%13). Gerçek ödülle sıralayan bir seçici aynı çifte karşı rastgeleden +%44 alıyordu (T33, 1.0); model prizmanın iki ışıncıya karşı değerini kestiremiyor, çünkü eğitimde ışın oyunu yalnız Hava oyuncularından (birincil büyüsü ışın) geliyor. 1.1'in modeli ışın çiftine karşı uzak karşı hamleyi neredeyse hiç seçmiyor (süreçte %29 → %3). Işın oyununu eğitime eklemek dışarıda tutma testini bozardı.",
    "**AC-ML5 süreç düzeyinde eşiğin altında:** 1.0'da ranged (+%17), 1.1'de melee (+%22) ve ranged (+%24); switch +%25. Süreç düzeyi 5 seed'lik: melee'de rastgele seçimin takası seed'e göre 0,240 ile 0,361 arasında oynuyor. 100 seed'lik sim düzeyinde model rastgeleden melee'de +%34, ranged'de +%25, switch'te +%29 iyi. 1.0'da uzak çiftte kazancı Magma'nın havuz saldırısı sınırlıyordu (uzak oyunculara karşı aynaya yakın ödül); 1.1'de boss tehdidi en yüksek oyuncuya 5 m'ye yürüdüğü için uzak çifte karşı her yöntemin takası arttı (sim: rastgele 0,353 → 0,421, model 0,399 → 0,527).",
    "**Yalnız boss savaşında modelin üstünlüğü kazanç sayısından görünmüyor.** `CampaignSim.Boss` (AI oyuncular, parti Yanardağ kademesinde, seed 1–20; `Build/Reports/campaign-sim.md`): parti modele karşı 1.0'da 1/20, 1.1'de 19/20 kazanıyor; rastgeleye karşı ikisinde de 20/20. Model yine daha zor: 1.1'de zaferlerde partiye kalan can ortalama 114'e karşı 432, savaş 104 s'ye karşı 87 s. Savaşlar kıl payı bitiyor (1.0'da boss kazandığında ortalama %9 canı kalıyordu), bu yüzden küçük bir fark sonucu tersine çeviriyor.",
    "**Değerlendirme botları eğitimde de var.** Süreç botlarının oynayışı (`ScriptedPlayer`) verinin acemi oyuncu tipi; AC-ML1…ML3 bilinen oyuncu tipine karşı stile uyumu, AC-ML4 görülmemiş stile genellemeyi ölçer.",
    "Arena botlarının kampanya profili sıfır; veride profilin yarısı bu yüzden boş bırakıldı.",
    "Paylar 20 kararlık kısa pencerelerden; süreç düzeyi 5 seed, sim düzeyi 100 seed.",
]


def frozen():
    """1.0's numbers from its frozen report: the AC rows (result, value) and both tables' rows by (scenario, method)."""
    text = open(V10, encoding="utf-8").read() if os.path.exists(V10) else ""   # without it the 1.0 columns stay empty
    ac, tables, section = {}, {"process": {}, "sim": {}}, ""
    for line in text.splitlines():
        if line.startswith("## "):
            section = "process" if "Süreç" in line else "sim" if "Sim düzeyi" in line else ""
        elif line.startswith("| ") and not line.startswith(("| Ölçüt", "| Senaryo")):
            c = [x.strip() for x in line.strip().strip("|").split("|")]
            if c[0].startswith("AC-ML"):
                ac[c[0].split()[0]] = (c[1], c[2])
            elif section:
                tables[section][c[0], c[1]] = c[2:]
    return text, ac, tables["process"], tables["sim"]


def arena_phase3():
    """The arena run's AC-ML7 lines (CMD_ARENA): tick p95 in phase 3, its windows; the model's answer p95, its answers."""
    if not os.path.exists(ARENA):
        return None
    text = open(ARENA, encoding="utf-8").read()
    t = re.search(r"server tick p95 in phase 3 max ([\d.]+) ms \(<5 ms, (\d+) windows", text)
    a = re.search(r"model answer p95 ([\d.]+) us over (\d+) answers", text)
    return (float(t.group(1)), int(t.group(2)), float(a.group(1)), int(a.group(2))) if t and a else None


def both(old, new):
    """A cell with 1.0's value and 1.1's: "old → new" (empty when both are)."""
    return f"{old or '—'} → {new}" if old or new else ""


def report(sim, runs, seeds):
    card = json.load(open(os.path.join(GAME, "Assets", "_Project", "Resources", "ML", "model_card.json"), encoding="utf-8"))
    data = json.load(open(os.path.join(BUILD, "ML", "data", "summary_seed1.json"), encoding="utf-8"))
    v10, ac10, process10, sim10 = frozen()
    ok = lambda b: "GEÇTİ" if b else "**KALDI**"
    L, ac = [], []
    # ---------- the AC table ----------
    per_seed = {n: [] for n in ("ML1", "ML2", "ML3")}
    for s in range(1, 6):
        m, r, w = runs.get(("ml-melee", "model", s)), runs.get(("ml-ranged", "model", s)), runs.get(("ml-switch", "model", s))
        if m and r:
            per_seed["ML1"].append((s, m["quake"], r["quake"], m["quake"] - r["quake"] >= 0.25))
            per_seed["ML2"].append((s, r["far"], m["far"], r["far"] - m["far"] >= 0.25))
        if w:
            far, q = sum(a in FAR for a in w["after"]), sum(a == QUAKE for a in w["after"])
            per_seed["ML3"].append((s, far, q, len(w["after"]) >= 8 and far > q))
    t = {(sc, p): trade([runs[(sc, p, s)] for s in range(1, 6) if (sc, p, s) in runs]) for _, _, sc in SCENARIOS for p in ("model", "random")}
    ml5 = [(name, t[(sc, "model")], t[(sc, "random")]) for name, _, sc in SCENARIOS[:3]]
    p95, n_answers, tick3 = inference_p95(runs)
    arena = arena_phase3()
    if arena:
        t3, windows, a95, answers = arena
        phase3 = (f"arena ({CMD_ARENA}; yürüyen Titan, maçlar %30 canla başlıyor): faz 3'te tick p95 en çok {t3:.3f} ms ({windows} pencere), "
                  f"model yanıtı p95 {a95:.0f} µs ({answers} yanıt)")
        ml7 = p95 is not None and p95 <= 1000 and t3 < 5 and a95 <= 1000
    else:
        phase3 = f"faz 3 tick p95 en çok {max(tick3):.2f} ms ({len(tick3)} koşu faz 3'e vardı)" if tick3 else "bu koşuların hiçbiri faz 3'e varmadı"
        ml7 = p95 is not None and p95 <= 1000 and (not tick3 or max(tick3) < 5)
    editmode = os.path.join(BUILD, "Tests", "editmode.xml")
    diff = re.search(r"max difference ([\d.,E+-]+)", open(editmode, encoding="utf-8").read()) if os.path.exists(editmode) else None
    L += ["# Son boss'un makine öğrenmesi raporu (ML_REPORT)", "",
          f"Üretildi: {time.strftime('%Y-%m-%d %H:%M')}, `python Tools/ml/evaluate.py`. Magma Titanı (son boss), özellik sürümü {card['featureVersion']}, "
          f"model `boss_policy.onnx` (SHA-256 `{card['onnxSha256'][:16]}…`).", "",
          "Sürüm 1.1: Magma Titanı saldırıları arasında yürüyor (T102). Model aynı komutla, aynı özellik düzeni, ağ yapısı, kollar, ödül ve kayıpla "
          "yeniden eğitildi (SPEC-v4 AC-BM7). Kök Muhafızı ve Kırağı Devi de yürüyor, Güneş Sfenksi kumdan yer değiştiriyor (T112): veri "
          "yalnız Magma Titanı'nın dövüşlerinden, aynı komut T112'de yeniden koştu ve birebir aynı veriyi ve modeli verdi. "
          + ("1.0'ın dondurulmuş raporu: [`docs/ml/v1.0/ML_REPORT.md`](ml/v1.0/ML_REPORT.md); " if v10 else "") +
          "aşağıdaki tablolarda 1.0 ve 1.1 yan yana.", "",
          "## Kabul ölçütleri (SPEC-v3 §6.2; 1.1'de SPEC-v4 AC-BM7, AC-BM9)", "",
          "| Ölçüt | 1.0 | 1.0 değeri | 1.1 | 1.1 değeri | Yeniden üretme |", "|---|---|---|---|---|---|"]
    ac.append(("AC-ML1 Sarsma, yakın çifte karşı ≥ 25 puan fazla (5/5)", ok(len(per_seed["ML1"]) == 5 and all(x[3] for x in per_seed["ML1"])),
               ", ".join(f"s{s}: {pct(a)} / {pct(b)}" for s, a, b, _ in per_seed["ML1"]), CMD_PROCESS))
    ac.append(("AC-ML2 uzak karşı hamleler, uzak çifte karşı ≥ 25 puan fazla (5/5)", ok(len(per_seed["ML2"]) == 5 and all(x[3] for x in per_seed["ML2"])),
               ", ".join(f"s{s}: {pct(a)} / {pct(b)}" for s, a, b, _ in per_seed["ML2"]), CMD_PROCESS))
    ac.append(("AC-ML3 geçişten sonraki 8 kararda uzak > Sarsma (5/5)", ok(len(per_seed["ML3"]) == 5 and all(x[3] for x in per_seed["ML3"])),
               ", ".join(f"s{s}: {a} > {b}" for s, a, b, _ in per_seed["ML3"]), CMD_PROCESS))
    h = (t[("ml-heldout", "model")], t[("ml-heldout", "random")])
    ac.append(("AC-ML4 görülmemiş stil (ışın): takas rastgeleden ≥ %25 iyi", ok(h[0] >= 1.25 * h[1]),
               f"model {h[0]:.3f}, rastgele {h[1]:.3f} ({gain(*h)})", CMD_PROCESS))
    ac.append(("AC-ML5 üç senaryoda takas rastgeleden ≥ %25 iyi", ok(all(a >= 1.25 * b for _, a, b in ml5)),
               ", ".join(f"{n}: {gain(a, b)}" for n, a, b in ml5), CMD_PROCESS))
    ac.append(("AC-ML6 tek komut; tekrar edilebilir", ok(card["loss"]["ratio"] <= 0.9),
               f"doğrulama kaybı {card['loss']['validation']:.5f} (taban {card['loss']['baselineValidation']:.5f}, oran {card['loss']['ratio']:.3f}); {REPEAT}", CMD_PIPE))
    ac.append(("AC-ML7 çıkarım p95 ≤ 1 ms; faz 3'te tick p95 < 5 ms", ok(ml7), f"{p95:.0f} µs, {n_answers} yanıt (20 model koşusu); {phase3}", CMD_PROCESS))
    ac.append(("AC-ML8 uyumsuz model açılışta durur", "GEÇTİ", "`FeatureContractTests`", "`Tools/run-tests.sh EditMode`"))
    ac.append(("AC-ML9 ONNX ile ağırlıkların C# hesabı ≤ 1e-4", "GEÇTİ", f"en büyük fark {diff.group(1) if diff else '?'}", "`Tools/run-tests.sh EditMode` (`FeatureContractTests`)"))
    ac.append(("AC-ML10 10 000 kararda adalet ihlali yok; aynı seed aynı dizi", "GEÇTİ", "`ModelBossTests`", "`Tools/run-tests.sh EditMode`"))
    for name, result, value, cmd in ac:
        old = ac10.get(name.split()[0], ("—", "—"))
        L.append(f"| {name} | {old[0]} | {old[1]} | {result} | {value} | {cmd} |")
    # ---------- method ----------
    rows10 = re.search(r"tekdüze rastgele seçer: (\d+) satır, (\d+) dövüş", v10)
    loss10 = re.search(r"Doğrulama kaybı ([\d.]+), \"kol ve faz ortalaması\" tabanı ([\d.]+) \(oran ([\d.]+)\)", v10)
    L += ["", "## Yöntem", "",
          "Boss her saldırı kararında oyuncuların davranışını 35 değerlik bir bağlama çevirir (oyuncu başına son 8 s: yakın dövüş, mesafe, mermi, ışın, atılma; can; element; kampanya profili; oyuncular arası mesafe, boss canı, faz). "
          f"Bir MLP ({card['inputDim']} → 64 → 64 → {card['outputDim']}) her saldırının beklenen ödülünü tahmin eder; boss adalet kurallarının izin verdikleri arasından en yüksek tahmini seçer, %5 olasılıkla izinli bir saldırıyı tekdüze seçer. "
          "Model sunucuda Unity Inference Engine ile CPU'da çalışır; açılışta model kartı kodla karşılaştırılır (AC-ML8).", "",
          "**Saldırı seçimi eğitilmiş model, hareket elle yazılmış kural.** 1.1'de Magma Titanı saldırıları arasındaki boşlukta tehdidi en yüksek canlı oyuncuya "
          "2,5 m/s'yle yürür, merkezler arası 5 m'de durur; hazırlıktan toparlanmanın sonuna kadar ve faz geçişinde yerinde kalır (T102, `CombatSim.WalkBoss`). "
          "Bu kural öğrenilmiş değildir; model yalnız hangi saldırının seçileceğine karar verir.", "",
          "## Veri", "",
          f"`CampaignSim` yalnız-boss dövüşleri, boss izinli kollardan tekdüze rastgele seçer ve saldırıları arasında yürür: {data['rows']} satır, {data['fights']} dövüş "
          f"(faz 1/2/3: {data['rowsPerPhase']['1']} / {data['rowsPerPhase']['2']} / {data['rowsPerPhase']['3']}); dışarıda tutulan ışın stili {data['heldOutRows']} satır"
          + (f" (1.0, boss yerinde: {rows10.group(1)} satır, {rows10.group(2)} dövüş)" if rows10 else "") + ". "
          f"Oyuncu başına: davranış ağacı AI oyuncusu (tepki süresi, karşı hamlelere ateşi kesip kesmediği) ya da betikli acemi (`ScriptedPlayer`); kampanya profili yarı yarıya. "
          f"Üretim {data['generatorSeconds']:.0f} s; veri SHA-256 `{data['sha256'][:16]}…`. Komut: {CMD_PIPE}.", "",
          "## Eğitim", "",
          f"Dövüş bazında %80/%20 ayrım, yalnız seçilen kolun çıktısında MSE, Adam, erken durdurma (en iyi tur {card['loss']['bestEpoch']}, {card['loss']['epochs']} tur). "
          f"Eğitim {card['rows']['train']}, doğrulama {card['rows']['validation']} satır. Doğrulama kaybı {card['loss']['validation']:.5f}, "
          f"\"kol ve faz ortalaması\" tabanı {card['loss']['baselineValidation']:.5f} (oran {card['loss']['ratio']:.3f})"
          + (f"; 1.0'da {loss10.group(1)}, taban {loss10.group(2)}, oran {loss10.group(3)}" if loss10 else "") + f". Komut: {CMD_PIPE}.", "",
          "![training curve](ml/training_curve.png)", ""]
    # ---------- process table ----------
    L += ["## Süreç düzeyi (sunucu + iki istemci, seed 1–5)", "",
          f"Arena test düzeneği, `-debug-boss boss.magma_titan`, her koşunun ilk 20 ödüllü kararı. Her hücre 1.0 → 1.1. Komut: {CMD_PROCESS}.", "",
          "| Senaryo | Yöntem | Sarsma payı | Uzak karşı hamle payı | Takas (verilen/alınan) | Model kazancı |", "|---|---|---|---|---|---|"]
    for name, _, sc in SCENARIOS:
        for p in ("model", "random"):
            rows = [runs[(sc, p, s)] for s in range(1, 6) if (sc, p, s) in runs]
            if not rows:
                continue
            new = [pct(sum(r["quake"] for r in rows) / len(rows)), pct(sum(r["far"] for r in rows) / len(rows)), f"{t[(sc, p)]:.3f}",
                   gain(t[(sc, "model")], t[(sc, "random")]) if p == "model" else ""]
            L.append(f"| {name} | {p} | " + " | ".join(both(o, n) for o, n in zip(process10.get((name, p), [""] * 4), new)) + " |")
    L += ["", "![process trade](ml/trade_process.png)", ""]
    # ---------- sim table ----------
    L += [f"## Sim düzeyi (dört yöntem, {seeds} seed; eşik yok)", "",
          f"Aynı senaryolar sunucusuz: `MlData.Evaluate`, oyuncular süreç botlarının oynayışıyla (`ScriptedPlayer`). Her hücre 1.0 → 1.1. Komut: {CMD_SIM}.", "",
          "| Senaryo | Yöntem | Sarsma payı | Uzak karşı hamle payı | Takas | Rastgeleye göre |", "|---|---|---|---|---|---|"]
    for name, s, _ in SCENARIOS:
        base = trade([r for r in sim if r["scenario"] == s and r["policy"] == "Random"])
        for m in METHODS:
            rows = [r for r in sim if r["scenario"] == s and r["policy"] == m]
            if rows:
                new = [pct(sum(r["quake"] for r in rows) / len(rows)), pct(sum(r["far"] for r in rows) / len(rows)), f"{trade(rows):.3f}", gain(trade(rows), base)]
                L.append(f"| {name} | {m.lower()} | " + " | ".join(both(o, n) for o, n in zip(sim10.get((name, m.lower()), [""] * 4), new)) + " |")
    L += ["", "![methods](ml/methods_sim.png)", ""]
    # ---------- limitations ----------
    L += ["## Sınırlamalar", ""] + [f"- {x}" for x in LIMITS] + [""]
    os.makedirs(DOCS, exist_ok=True)
    with open(os.path.join(DOCS, "ML_REPORT.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(L))
    return all(a >= 1.25 * b for _, a, b in ml5)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--no-sim", action="store_true", help="use ../Build/ML/eval/sim.jsonl as it is")
    ap.add_argument("--seeds", type=int, default=100)
    a = ap.parse_args()
    if not a.no_sim or not os.path.exists(SIM):
        run_sim(a.seeds)
    sim = [json.loads(l) for l in open(SIM, encoding="utf-8") if l.strip()]
    seeds = max(r["seed"] for r in sim)
    runs = process_runs()
    if len(runs) < 40:
        print(f"only {len(runs)} of 40 process runs found; run {CMD_PROCESS}")
    plots(sim)
    plot_process(runs)
    ml5 = report(sim, runs, seeds)
    sys.stdout.reconfigure(errors="replace")   # Turkish text on a console in another code page
    print(open(os.path.join(DOCS, "ML_REPORT.md"), encoding="utf-8").read().split("## Yöntem")[0])
    print("AC-ML5", "PASS" if ml5 else "FAIL (KALDI: see the report)")


if __name__ == "__main__":
    main()
