using System;
using System.Collections.Generic;
using System.Linq;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using FishNet.Transporting;

namespace EG.Net
{
    /// Networked player body. Poses come from MatchServer's per-tick snapshots (server authoritative); everything
    /// else is server-written SyncVars. Clients only send intents through the RPCs below.
    public sealed class PlayerAvatar : NetworkBehaviour
    {
        public static readonly List<PlayerAvatar> All = new();
        public static event Action<PlayerAvatar> ClientAdded, ClientRemoved;
        /// The server's answer to this client's purchase (Reject code, item id): only the buyer hears it.
        public static event Action<byte, ushort> ClientShopResult;

        public readonly SyncVar<int> Slot = new(-1);
        public readonly SyncVar<byte> Element = new();
        public readonly SyncVar<int> Hp = new(), MaxHp = new(), Mana = new(), MaxMana = new();
        public readonly SyncVar<bool> Alive = new(true);
        public readonly SyncVar<uint> Cooldown0End = new(), Cooldown1End = new(), DashCooldownEnd = new(), InvulnerableEnd = new();
        public readonly SyncVar<uint> Cooldown2End = new(), Cooldown3End = new();   // the E and R spells' (T44: the HUD's four slots)
        public readonly SyncVar<ushort> StatusMask = new(), ChannelSpell = new();
        public readonly SyncVar<CharacterView> Character = new();   // level, XP, gold, stats (server-owned)
        public readonly SyncVar<ushort[]> Owned = new(Array.Empty<ushort>());   // weapons, then spells, owned (T53: the inventory)
        public readonly SyncVar<ushort> Weapon = new();   // weapon in hand as confirmed by the server (0 = none)

        /// The list to assign to Owned now, or null while `sent` still holds it: an array SyncVar goes out again on every
        /// assignment, so the server compares first (T53: 100 ticks without a purchase, one assignment).
        public static ushort[] OwnedUpdate(ushort[] sent, EG.Core.CharacterState c) =>
            sent != null && sent.SequenceEqual(c.Weapons.Concat(c.Spells)) ? null : c.Weapons.Concat(c.Spells).ToArray();

        public override void OnStartClient() { All.Add(this); ClientAdded?.Invoke(this); }
        public override void OnStopClient() { All.Remove(this); ClientRemoved?.Invoke(this); }

        // Ownership is NOT enforced by FishNet here on purpose: the server checks sender == Owner itself so a
        // foreign command is observable (logged as not_owner) instead of silently dropped client-side.

        [ServerRpc(RequireOwnership = false)]
        public void CmdInput(NetIntent intent, Channel channel = FishNet.Transporting.Channel.Unreliable, NetworkConnection sender = null)
            => MatchServer.Instance?.ServerIntent(this, sender, intent);

        [ServerRpc(RequireOwnership = false)]
        public void CmdSelectElement(byte element, NetworkConnection sender = null) => MatchServer.Instance?.ServerLobby(this, sender, LobbyCmd.Element, element);

        [ServerRpc(RequireOwnership = false)]
        public void CmdSetReady(bool ready, NetworkConnection sender = null) => MatchServer.Instance?.ServerLobby(this, sender, LobbyCmd.Ready, (byte)(ready ? 1 : 0));

        /// The pause menu (T46): a solo server stops the battle; any other refuses.
        [ServerRpc(RequireOwnership = false)]
        public void CmdPause(bool paused, NetworkConnection sender = null) => MatchServer.Instance?.ServerLobby(this, sender, LobbyCmd.Pause, (byte)(paused ? 1 : 0));

        [ServerRpc(RequireOwnership = false)]
        public void CmdAllocateStat(byte stat, int points, NetworkConnection sender = null) => MatchServer.Instance?.ServerAllocate(this, sender, stat, points);

        [ServerRpc(RequireOwnership = false)]
        public void CmdEquipWeapon(byte slot, ushort weapon, NetworkConnection sender = null) => MatchServer.Instance?.ServerInventory(this, sender, "equip_weapon", slot, weapon);

        [ServerRpc(RequireOwnership = false)]
        public void CmdEquipSpell(byte slot, ushort spell, NetworkConnection sender = null) => MatchServer.Instance?.ServerInventory(this, sender, "equip_spell", slot, spell);

        [TargetRpc]
        public void TargetShopResult(NetworkConnection conn, byte reason, ushort id) => ClientShopResult?.Invoke(reason, id);

        [ServerRpc(RequireOwnership = false)]
        public void CmdBuy(ushort id, NetworkConnection sender = null) => MatchServer.Instance?.ServerInventory(this, sender, "buy", 0, id);

        [ServerRpc(RequireOwnership = false)]
        public void CmdUseItem(byte kind, NetworkConnection sender = null) => MatchServer.Instance?.ServerInventory(this, sender, "use_item", kind, 0);

        /// E at a treasure chest (T29c): the server checks reach, that it is shut and that no enemy is near.
        [ServerRpc(RequireOwnership = false)]
        public void CmdOpenChest(int key, NetworkConnection sender = null) => MatchServer.Instance?.ServerInventory(this, sender, "open_chest", key, 0);

        [ServerRpc(RequireOwnership = false)]
        public void CmdRematch(NetworkConnection sender = null) => MatchServer.Instance?.ServerLobby(this, sender, LobbyCmd.Rematch, 0);

        /// The level select (T32): which campaign level the party plays; the server checks it is open.
        [ServerRpc(RequireOwnership = false)]
        public void CmdSelectLevel(byte index, NetworkConnection sender = null) => MatchServer.Instance?.ServerLobby(this, sender, LobbyCmd.Level, index);
    }

    public enum LobbyCmd : byte { Element, Ready, Rematch, Level, Pause }
}
