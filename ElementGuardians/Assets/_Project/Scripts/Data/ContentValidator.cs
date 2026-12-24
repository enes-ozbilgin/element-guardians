using System;
using System.Collections.Generic;
using EG.Core;

namespace EG.Data
{
    /// Rule-level checks on the data set. An empty result means the content is safe to run.
    public static class ContentValidator
    {
        public static List<string> Validate(ContentRegistry registry)
        {
            var errors = new List<string>();
            var ids = new HashSet<ushort>();
            var keys = new HashSet<string>();
            void Id(ushort id, string key, string what)
            {
                if (id == 0) errors.Add($"{what} '{key}' has id 0");
                if (!ids.Add(id)) errors.Add($"Duplicate id {id} ({key})");
                if (registry.RetiredIds.Contains(id)) errors.Add($"{key} reuses retired id {id}");
                if (string.IsNullOrWhiteSpace(key) || !keys.Add(key)) errors.Add($"Missing or duplicate key '{key}'");
            }

            foreach (var s in registry.Statuses)
            {
                var d = s.Def; Id(d.Id, d.Key, "Status");
                if (d.Id >= CombatSim.VulnerableStatusId) errors.Add($"{d.Key}: status ids must be 1..{CombatSim.VulnerableStatusId - 1}");
                if (d.Duration <= 0f) errors.Add($"{d.Key}: duration must be > 0");
            }

            var statusIds = new HashSet<ushort>(); foreach (var s in registry.Statuses) statusIds.Add(s.Def.Id);
            void StatusRef(ushort id, string owner) { if (id != 0 && !statusIds.Contains(id)) errors.Add($"{owner}: unknown status {id}"); }

            var spells = new Dictionary<ushort, SpellDef>();
            foreach (var s in registry.Spells)
            {
                var d = s.Def; Id(d.Id, d.Key, "Spell"); spells[d.Id] = d;
                if (d.Cooldown < 0f || d.ManaCost < 0f || d.ManaPerSecond < 0f) errors.Add($"{d.Key}: negative cost or cooldown");
                StatusRef(d.StatusId, d.Key); StatusRef(d.SecondaryStatusId, d.Key);
                switch (d.Family)
                {
                    case SpellFamily.Projectile:
                        if (d.Speed <= 0 || d.Radius <= 0 || d.Range <= 0 || d.Energy <= 0 || d.Damage <= 0 || d.ClashCoefficient <= 0)
                            errors.Add($"{d.Key}: projectile needs Speed, Radius, Range, Energy, Damage, ClashCoefficient > 0");
                        if (d.ChargeMax > 0 && (d.ChargeMin < 0 || d.ChargeMax <= d.ChargeMin || d.ChargeScaleMax < 1))
                            errors.Add($"{d.Key}: charged projectile needs 0 <= ChargeMin < ChargeMax and ChargeScaleMax >= 1");
                        break;
                    case SpellFamily.Beam:
                        if (d.Power <= 0 || d.Range <= 0 || d.Width <= 0 || d.MaxChannel <= 0 || d.ManaPerSecond <= 0)
                            errors.Add($"{d.Key}: beam needs Power, Range, Width, MaxChannel, ManaPerSecond > 0");
                        break;
                    case SpellFamily.Area:
                        if (d.Radius <= 0 || d.Range <= 0 || d.Duration <= 0 || d.PulseInterval <= 0 || (d.Damage <= 0 && d.Heal <= 0))
                            errors.Add($"{d.Key}: area needs Radius, Range, Duration, PulseInterval > 0 and Damage or Heal");
                        break;
                    case SpellFamily.Melee:
                        if (d.Range <= 0 || d.ArcDeg <= 0 || d.ArcDeg > 360 || d.Damage <= 0 || d.ComboSteps < 1 || (d.ComboSteps > 1 && d.ComboWindow <= 0) || d.Push < 0)
                            errors.Add($"{d.Key}: melee needs Range, Damage > 0, 0 < ArcDeg <= 360, ComboSteps >= 1 (with ComboWindow > 0 when > 1), Push >= 0");
                        if (d.Lunge < 0 || d.Invulnerable < 0) errors.Add($"{d.Key}: Lunge and Invulnerable must be >= 0");
                        break;
                    case SpellFamily.Ward:
                        if (d.WardKind == WardKind.Wall && (d.Durability <= 0 || d.WallLength <= 0 || d.Duration <= 0))
                            errors.Add($"{d.Key}: wall needs Durability, WallLength, Duration > 0");
                        if (d.WardKind == WardKind.Self && d.StatusId == 0)
                            errors.Add($"{d.Key}: self ward needs a status");
                        if (d.WardKind == WardKind.Ally && (d.StatusId == 0 || d.Range <= 0))
                            errors.Add($"{d.Key}: ally ward needs a status and Range > 0");
                        break;
                }
            }

            foreach (var w in registry.Weapons)
            {
                var d = w.Def; Id(d.Id, d.Key, "Weapon");
                if (d.Tier < 1 || d.Tier > 3 || d.TierMultiplier <= 0f) errors.Add($"{d.Key}: needs Tier 1..3 and TierMultiplier > 0");
                foreach (var sid in new[] { d.LeftSpell, d.RightSpell })
                {
                    if (sid == 0) continue;   // the element's own spell
                    if (!spells.TryGetValue(sid, out var sp)) errors.Add($"{d.Key}: unknown spell {sid}");
                    else if (sp.Element != Element.None) errors.Add($"{d.Key}: weapon spell {sp.Key} must be element-less (the caster's element applies)");
                }
            }

            foreach (var e in registry.Elements)
            {
                var d = e.Def;
                StatusRef(d.OnHitStatus, d.Key);
                foreach (var sid in new[] { d.PrimarySpell, d.SecondarySpell })
                {
                    if (!spells.TryGetValue(sid, out var sp)) errors.Add($"Element {d.Key}: unknown spell {sid}");
                    else if (sp.Element != d.Element) errors.Add($"Element {d.Key}: spell {sp.Key} belongs to {sp.Element}");
                }
            }

            // SPEC-v4 §5.2: the floors hold on the time an attack takes (the rule's in scope, its own out of it): a boss's
            // attack MinTelegraph, an NPC's t_min.
            var tr = registry.Telegraphs;
            if (!(tr.NpcBase > 0f && tr.BossBase > 0f && tr.BaseArea > 0f && tr.Growth > 0f && tr.Min > 0f && tr.Min <= tr.Max))
                errors.Add("Telegraphs: needs NpcBase, BossBase, BaseArea, Growth > 0 and 0 < Min <= Max");
            var seen = new HashSet<BossAttackAsset>();
            float floor = registry.Boss != null ? registry.Boss.Def.MinTelegraph : 0.6f;
            void CheckAttack(BossAttackAsset a, float bodyRadius = -1f)   // -1: a counter every boss shares, never by the rule
            {
                if (a == null) { errors.Add("Null boss attack"); return; }
                if (!seen.Add(a)) return;
                var d = a.Def; Id(d.Id, d.Key, "Attack");
                float telegraph = bodyRadius >= 0f && !registry.Counters.Contains(a) ? tr.Telegraph(d, bodyRadius) : d.Telegraph;
                if (telegraph < floor) errors.Add($"{d.Key}: telegraph {telegraph}s is below the {floor}s readability floor");
                if (d.Active <= 0 || d.Recovery <= 0) errors.Add($"{d.Key}: needs Active and Recovery > 0");
                if (d.Cooldown < 0f) errors.Add($"{d.Key}: Cooldown must be >= 0");
                if (d.Emitters.Length == 0) errors.Add($"{d.Key}: no emitters");
                foreach (var em in d.Emitters)
                {
                    StatusRef(em.StatusId, d.Key);
                    string bad = em.Pattern switch
                    {
                        PatternKind.Fan or PatternKind.Ring => em.Count <= 0 || em.Speed <= 0 || em.Radius <= 0 || em.Energy <= 0 ? "needs Count, Speed, Radius, Energy > 0" : null,
                        PatternKind.Beam => em.Power <= 0 || em.Length <= 0 || em.Width <= 0 || em.Duration <= 0 ? "needs Power, Length, Width, Duration > 0" : null,
                        PatternKind.Circles => em.Radius <= 0 || em.Damage <= 0 || em.Pulse < 0 ? "needs Radius, Damage > 0 and Pulse >= 0" : null,
                        PatternKind.Spikes => em.Count <= 0 || em.Radius <= 0 || em.Damage <= 0 ? "needs Count, Radius, Damage > 0" : null,
                        PatternKind.Burrow => em.Duration <= 0 ? "needs Duration > 0" : null,
                        PatternKind.Wall => em.Length <= 0 || em.Duration <= 0 || em.Power <= 0 || em.MinRange < 0 ? "needs Length, Duration, Power > 0 and MinRange >= 0" : null,
                        PatternKind.ExpandingRing => em.Speed <= 0 || em.Width <= 0 || em.Damage <= 0 ? "needs Speed, Width, Damage > 0" : null,
                        PatternKind.Shove => (em.Damage <= 0 && em.Push == 0) || em.Radius < 0 || em.MinRange < 0 || (em.Push != 0 && em.Duration <= 0)
                            ? "needs Damage > 0 or Push, Radius and MinRange >= 0, Duration > 0 with Push" : null,
                        PatternKind.Mirror => em.Duration <= 0 ? "needs Duration > 0" : null,
                        PatternKind.Prism => em.Duration <= 0 || em.Power <= 0 || em.Length <= 0 || em.Width <= 0 ? "needs Duration, Power, Length, Width > 0" : null,
                        PatternKind.Tornado => em.Count <= 0 || em.Speed <= 0 || em.Radius <= 0 || em.Damage <= 0 || em.Duration <= 0 ? "needs Count, Speed, Radius, Damage, Duration > 0" : null,
                        PatternKind.Lightning => em.Count <= 0 || em.Radius <= 0 || em.Damage <= 0 || (em.Count > 1 && em.MinRange <= 0) ? "needs Count, Radius, Damage > 0 (and MinRange > 0 with more than one mark)" : null,
                        PatternKind.Gust => em.SpreadDeg <= 0 || em.SpreadDeg > 360 || em.Radius <= 0 || (em.Damage <= 0 && em.Push == 0) || (em.Push != 0 && em.Duration <= 0)
                            ? "needs 0 < SpreadDeg <= 360, Radius > 0, Damage > 0 or Push, Duration > 0 with Push" : null,
                        PatternKind.Summon => em.Count <= 0 || em.EnemyIds == null || em.EnemyIds.Length == 0 ? "needs Count > 0 and EnemyIds"
                            : Array.Find(em.EnemyIds, id => !registry.Enemies.Exists(x => x.Def.Id == id)) is var missing && missing != 0 ? $"names unknown enemy {missing}" : null,
                        _ => "unknown pattern",
                    };
                    if (bad != null) errors.Add($"{d.Key}: {em.Pattern} emitter {bad}");
                    if (em.Repeats > 1 && em.Interval <= 0) errors.Add($"{d.Key}: repeated emitter needs Interval > 0");
                }
            }

            // SPEC-v3 §5.1: a square matrix, 1 on its diagonal, and every element in play inside it
            var aff = registry.Affinity != null ? registry.Affinity.Def : null;
            if (aff == null) errors.Add("Affinity matrix missing");
            else
            {
                if (aff.Size <= 0 || aff.Table == null || aff.Table.Length != aff.Size * aff.Size) errors.Add($"Affinity: the table must be square ({aff.Size}² entries)");
                else for (int i = 0; i < aff.Size; i++) if (aff.Table[i * aff.Size + i] != 1f) errors.Add($"Affinity: diagonal entry for {(Element)i} must be 1");
                if (aff.Table != null) foreach (var x in aff.Table) if (x <= 0f) { errors.Add("Affinity: multipliers must be > 0"); break; }
            }
            void ElementOf(Element e, string who)
            {
                if (e == Element.None) errors.Add($"{who}: no element");
                else if (aff != null && (int)e >= aff.Size) errors.Add($"{who}: element {e} is outside the Affinity matrix");
            }
            foreach (var el in registry.Elements) ElementOf(el.Def.Element, el.Def.Key);
            float fastest = float.MaxValue;   // SPEC-v4 §7.1: a boss walks at most 60 % of the slowest element's speed
            foreach (var el in registry.Elements) fastest = Math.Min(fastest, 0.6f * el.Def.Speed);

            void CheckBoss(BossAsset b)
            {
                string who = string.IsNullOrEmpty(b.Def.Key) ? "Boss" : b.Def.Key;
                var phases = b.Def.Phases ?? Array.Empty<BossPhaseDef>();
                if (phases.Length < 2) errors.Add($"{who} needs at least two phases");
                if (b.Phases.Count != phases.Length) errors.Add($"{who} needs one attack list per phase");
                bool windy = false;
                for (int i = 0; i < phases.Length; i++)
                {
                    if (phases[i].Resist == null || phases[i].Resist.Length != 6) errors.Add($"{who} phase resist table needs 6 entries (index = Element)");
                    ElementOf(phases[i].Element, $"{who} phase {i + 1}");
                    if (i > 0 && !(phases[i].AtFraction > 0f && phases[i].AtFraction < phases[i - 1].AtFraction && phases[i].AtFraction < 1f))
                        errors.Add($"{who} phase {i + 1} threshold must be in (0, 1) and below the previous phase");
                    if (i < b.Phases.Count && b.Phases[i].Attacks.Count == 0) errors.Add($"{who} phase {i + 1} has no attacks");
                    else if (i < b.Phases.Count && b.Phases[i].Attacks.TrueForAll(a => a != null && a.Def.Cooldown > 0f))   // BossBrain.Mask's last resort
                        errors.Add($"{who} phase {i + 1}: every attack has a cooldown; one must have none");
                    if (phases[i].Wind < 0f) errors.Add($"{who} phase {i + 1}: Wind must be >= 0");
                    if (phases[i].Ice < 0f) errors.Add($"{who} phase {i + 1}: Ice must be >= 0");
                    if (phases[i].MoveSpeed < 0f || phases[i].MoveSpeed > fastest || phases[i].PreferredRange < 0f)
                        errors.Add($"{who} phase {i + 1}: MoveSpeed must be in [0, {fastest} m/s] (a player can always walk away) and PreferredRange >= 0");
                    if (phases[i].LavaSpeed < 0f || (phases[i].LavaSpeed > 0f && (phases[i].LavaMin <= 0f || phases[i].LavaDamage <= 0f)))
                        errors.Add($"{who} phase {i + 1}: lava needs LavaSpeed >= 0, and LavaMin, LavaDamage > 0 with it");
                    windy |= phases[i].Wind > 0f;
                }
                if (windy && b.Def.WindPeriod <= 0f) errors.Add($"{who}: a windy boss needs WindPeriod > 0");
                foreach (var list in b.Phases)
                    foreach (var a in list.Attacks) CheckAttack(a, b.Def.BodyRadius);
            }
            if (registry.Boss == null) errors.Add("Registry has no boss");
            else CheckBoss(registry.Boss);
            var levelBosses = new HashSet<BossAsset>();
            foreach (var m in registry.Maps)
                if (m != null && m.Boss != null && levelBosses.Add(m.Boss)) { Id(m.Boss.Def.Id, m.Boss.Def.Key, "Boss"); CheckBoss(m.Boss); }
            foreach (var a in registry.Counters) CheckAttack(a);
            foreach (var it in registry.Items)
            {
                var d = it.Def; Id(d.Id, d.Key, "Item");
                if (d.StackLimit < 1) errors.Add($"{d.Key}: StackLimit must be >= 1");
                if (d.Kind != ItemKind.Phoenix && !(d.Amount > 0f && d.Amount <= 1f)) errors.Add($"{d.Key}: a potion restores 0 < Amount <= 1 of the bar");
            }
            foreach (var t in registry.Talismans)
            {
                var d = t.Def; Id(d.Id, d.Key, "Talisman");
                if (string.IsNullOrWhiteSpace(d.Name)) errors.Add($"{d.Key}: needs a Name for the shop");
                if (d.Speed < 0f || d.Spell < 0f || d.MaxHp < 0 || d.ResistCut < 0f || d.ResistCut >= 1f) errors.Add($"{d.Key}: bonuses are >= 0 and ResistCut < 1");
                if (d.Speed == 0f && d.Spell == 0f && d.MaxHp == 0 && d.ResistCut == 0f) errors.Add($"{d.Key}: gives no bonus");
                if (d.ResistCut > 0f && d.Resist == Element.None) errors.Add($"{d.Key}: ResistCut needs a Resist element");
            }
            foreach (var kind in new[] { ItemKind.HealthPotion, ItemKind.ManaPotion, ItemKind.Phoenix })
                if (registry.Items.FindAll(x => x.Def.Kind == kind).Count != 1) errors.Add($"Need exactly one {kind} item");
            foreach (var ss in registry.SpellSets)
            {
                var d = ss.Def; Id(d.Id, d.Key, "Spell set");
                foreach (var e in new[] { Element.Fire, Element.Water, Element.Earth, Element.Air })
                {
                    int n = 0;
                    foreach (var sid in d.Spells) if (spells.TryGetValue(sid, out var sp) && sp.Element == e) n++;
                    if (n != 1) errors.Add($"{d.Key}: needs exactly one {e} spell");
                }
                foreach (var sid in d.Spells) if (!spells.ContainsKey(sid)) errors.Add($"{d.Key}: unknown spell {sid}");
            }
            var common = registry.Shops.FindAll(x => x.Def.Common);
            if (common.Count != 1) errors.Add("Need exactly one Common shop");
            foreach (var sh in registry.Shops)
            {
                var d = sh.Def; Id(d.Id, d.Key, "Shop");
                foreach (var e in d.Entries)
                {
                    bool known = registry.Items.Exists(x => x.Def.Id == e.Id) || registry.Weapons.Exists(x => x.Def.Id == e.Id) || spells.ContainsKey(e.Id)
                                 || registry.SpellSets.Exists(x => x.Def.Id == e.Id) || registry.Talismans.Exists(x => x.Def.Id == e.Id);
                    if (!known) errors.Add($"{d.Key}: sells unknown id {e.Id}");
                    if (e.Price <= 0) errors.Add($"{d.Key}: price of {e.Id} must be > 0");
                    if (!d.Common && common.Count == 1 && Array.Exists(common[0].Def.Entries, x => x.Id == e.Id)) errors.Add($"{d.Key}: {e.Id} is already in the common stock");
                }
                if (!d.Common && (d.Entries.Length < 2 || d.Entries.Length > 3)) errors.Add($"{d.Key}: a biome shop sells 2-3 things of its own (AC-S3)");
            }
            var placed = new HashSet<UnityEngine.Object>();
            foreach (var m in registry.Maps)
            {
                if (m == null) { errors.Add("Null map in the registry"); continue; }
                Id(m.Id, m.Key, "Map");
                if (m.Boundary.Length < 3) errors.Add($"{m.Key}: needs a boundary of 3+ points");
                if (m.Waypoints.Length > MapDef.MaxWaypoints) errors.Add($"{m.Key}: {m.Waypoints.Length} waypoints, at most {MapDef.MaxWaypoints}");
                foreach (var l in m.Links)
                    if (l.x < 0 || l.y < 0 || l.x >= m.Waypoints.Length || l.y >= m.Waypoints.Length) errors.Add($"{m.Key}: link {l} out of range");
                if (m.Chests.Length >= MapAsset.ChestsPerMap) errors.Add($"{m.Key}: at most {MapAsset.ChestsPerMap - 1} chests");
                if (m.ArenaRadius <= 0f || m.ArenaCenter != UnityEngine.Vector2.zero) errors.Add($"{m.Key}: needs its boss arena, at the origin");
                if (m.Spawns.Length < registry.Player.MaxPlayers) errors.Add($"{m.Key}: needs one spawn per player");
                foreach (var z in m.Zones)
                    foreach (var id in z.Enemies ?? Array.Empty<ushort>())
                        if (!registry.Enemies.Exists(x => x.Def.Id == id)) errors.Add($"{m.Key}: zone enemy {id} is not in the content");
                foreach (var p in m.Props)
                    if (p.Prop == null) errors.Add($"{m.Key}: a prop without a PropAsset");
                    else if (placed.Add(p.Prop))
                    {
                        Id(p.Prop.Def.Id, p.Prop.Def.Key, "Prop");
                        if (p.Prop.Def.Radius <= 0f || p.Prop.Def.MaxHp <= 0) errors.Add($"{p.Prop.Def.Key}: needs Radius and MaxHp > 0");
                    }
                foreach (var ch in m.Chests)
                    if (ch.Chest == null) errors.Add($"{m.Key}: a chest without a ChestAsset");
                    else if (placed.Add(ch.Chest)) Id(ch.Chest.Def.Id, ch.Chest.Def.Key, "Chest");
            }
            foreach (var en in registry.Enemies)
            {
                var d = en.Def; Id(d.Id, d.Key, "Enemy");
                ElementOf(d.Element, d.Key);
                bool healer = d.HealBoss > 0f;   // a boss's rooted minion (T38): it may stand still and never attack
                if (d.MaxHp <= 0 || d.Radius <= 0 || d.Leash <= 0 || d.Recovery < 0 || d.Gold < 0 || d.Xp < 0 || d.HealBoss < 0
                    || (healer ? d.Speed < 0 || d.Damage < 0 || d.Aggro < 0 : d.Speed <= 0 || d.Damage <= 0 || d.Aggro <= 0))
                    errors.Add($"{d.Key}: needs MaxHp, Radius, Leash > 0, Speed, Damage, Aggro > 0 (>= 0 for a healing minion) and Recovery, Gold, Xp, HealBoss >= 0");
                float windup = tr.Windup(d);
                if (windup < tr.Min) errors.Add($"{d.Key}: windup {windup}s is below the {tr.Min}s readability floor");
                string bad = d.Archetype switch
                {
                    Archetype.Melee => d.Reach <= 0 || d.ArcDeg <= 0 || d.ArcDeg > 360 ? "melee needs Reach > 0 and 0 < ArcDeg <= 360" : null,
                    Archetype.Ranged => !(d.KeepMin > 0 && d.KeepMin < d.KeepMax) || d.ProjectileSpeed <= 0 || d.ProjectileRadius <= 0
                        ? "ranged needs 0 < KeepMin < KeepMax and ProjectileSpeed, ProjectileRadius > 0" : null,
                    Archetype.Charger => d.ChargeSpeed <= 0 || d.ChargeDistance <= 0 || d.Stun < 0 ? "charger needs ChargeSpeed, ChargeDistance > 0 and Stun >= 0" : null,
                    _ => "unknown archetype",
                };
                if (bad != null) errors.Add($"{d.Key}: {bad}");
            }
            if (registry.Player.MaxPlayers < 1 || registry.Arena.Spawns.Length < registry.Player.MaxPlayers)
                errors.Add("Need MaxPlayers >= 1 and one arena spawn per player");
            if (registry.Boss != null && registry.Boss.Def.MaxHp <= 0) errors.Add("Boss needs MaxHp > 0");
            var ps = registry.Player;
            if (ps.MaxMana <= 0 || ps.Radius <= 0 || ps.DashDuration <= 0 || ps.WeaponSwitchTime < 0) errors.Add("Player stats must be > 0");
            if (ps.StartLoadout == null || ps.StartLoadout.Length != 3) errors.Add("StartLoadout needs exactly 3 slots");
            else foreach (var wid in ps.StartLoadout)
                if (wid != 0 && !registry.Weapons.Exists(w => w.Def.Id == wid)) errors.Add($"StartLoadout: unknown weapon {wid}");
            foreach (var e in registry.Elements)
            {
                var d = e.Def;
                if (d.MaxHp <= 0 || d.Speed <= 0 || d.DamageOut <= 0 || d.DamageTaken <= 0 || d.HealOthers <= 0 || d.SelfBuff <= 0)
                    errors.Add($"{d.Key}: role values (MaxHp, Speed, multipliers) must be > 0");
            }
            return errors;
        }
    }
}
