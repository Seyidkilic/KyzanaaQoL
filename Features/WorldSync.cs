using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// The island as it is now, for a player who comes back in the middle of a game. Their machine builds the untouched
    /// island from the seed; the host then sends what has changed: harvested objects, buildings, chests, the ship, the
    /// clock, dropped items, mobs, battle shrines and graves. All ids are the host's.
    /// </summary>
    internal static class WorldSync
    {
        private struct Build { public int Item, Rotation; }
        private struct Spawn { public int Type, Guardian, Boss; public float Multiplier, BossMultiplier; }

        private static int generatedEnd = -1;
        private static readonly HashSet<int> generated = new HashSet<int>(), interactive = new HashSet<int>();
        private static readonly Dictionary<int, Build> builds = new Dictionary<int, Build>();
        private static readonly Dictionary<int, Spawn> spawns = new Dictionary<int, Spawn>();

        private static readonly AccessTools.FieldRef<Boat, Component[]> boatParts = AccessTools.FieldRefAccess<Boat, Component[]>("repairs");
        private static readonly AccessTools.FieldRef<Boat, bool> boatGems = AccessTools.FieldRefAccess<Boat, bool>("gemsDiscovered");
        private static readonly AccessTools.FieldRef<ShrineInteractable, int[]> shrineMobs = AccessTools.FieldRefAccess<ShrineInteractable, int[]>("mobIds");

        /// <summary>What the island generator made, noted on every machine the moment it is finished.</summary>
        internal static void NoteGeneration()
        {
            generated.Clear();
            interactive.Clear();
            generatedEnd = ResourceManager.globalId;
            foreach (KeyValuePair<int, GameObject> entry in ResourceManager.Instance.list)
            {
                if (entry.Value == null || entry.Key < 0 || entry.Key >= generatedEnd) continue;
                generated.Add(entry.Key);
                if (entry.Value.GetComponentInChildren<Interactable>(true) != null) interactive.Add(entry.Key);
            }
        }

        // Ids start over with every game scene.
        [HarmonyPatch(typeof(ResourceManager), "Awake")]
        internal static class WorldResetPatch
        {
            private static void Postfix()
            {
                generatedEnd = -1;
                generated.Clear();
                interactive.Clear();
                builds.Clear();
                spawns.Clear();
            }
        }

        [HarmonyPatch(typeof(BuildManager), "BuildItem")]
        internal static class WorldBuildPatch
        {
            private static void Postfix(int itemID, int objectId, int yRotation) { builds[objectId] = new Build { Item = itemID, Rotation = yRotation }; }
        }

        [HarmonyPatch(typeof(MobSpawner), "SpawnMob")]
        internal static class WorldSpawnPatch
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix(int mobType, int mobId, float multiplier, float bossMultiplier, Mob.BossType bossType, int guardianType)
            {
                spawns[mobId] = new Spawn { Type = mobType, Guardian = guardianType, Boss = (int)bossType, Multiplier = multiplier, BossMultiplier = bossMultiplier };
            }
        }

        private static HashSet<int> ShipParts()
        {
            var ids = new HashSet<int>();
            Component[] parts = Boat.Instance != null ? boatParts(Boat.Instance) : null;
            if (parts != null) foreach (Component part in parts) if (!ReferenceEquals(part, null)) ids.Add(((RepairInteract)part).GetId());
            return ids;
        }

        private static void Put(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }

        private static Vector3 Vec(BinaryReader r) { return new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); }

        // A section is written completely or not at all, so one object in a strange state cannot spoil the rest.
        private static void Section(BinaryWriter w, string name, Action<BinaryWriter> write)
        {
            byte[] data = new byte[0];
            try
            {
                using (var stream = new MemoryStream())
                {
                    write(new BinaryWriter(stream));
                    data = stream.ToArray();
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("World sync, " + name + " left out: " + e); }
            w.Write(data.Length);
            w.Write(data);
        }

        private static void Section(BinaryReader r, string name, Action<BinaryReader> read)
        {
            byte[] data = r.ReadBytes(r.ReadInt32());
            if (data.Length == 0) return;
            try { read(new BinaryReader(new MemoryStream(data))); }
            catch (Exception e) { Plugin.Log.LogWarning("World sync, " + name + ": " + e); }
        }

        private static void List<T>(BinaryWriter w, IEnumerable<T> items, Action<T> write)
        {
            var list = new List<T>(items);
            w.Write(list.Count);
            foreach (T item in list) write(item);
        }

        // ---------------------------------------------------------------- host

        public static void Write(BinaryWriter world, int forClient)
        {
            ResourceManager resources = ResourceManager.Instance;
            Section(world, "clock", w =>
            {
                w.Write(GameManager.instance.currentDay);
                w.Write(DayCycle.time);
                w.Write(DayCycle.totalTime);
            });
            Section(world, "resources", w =>
            {
                w.Write(generatedEnd);
                HashSet<int> ship = ShipParts();
                var gone = new List<int>();
                var hurt = new List<KeyValuePair<int, int>>();
                foreach (int id in generated)
                {
                    if (ship.Contains(id)) continue;
                    GameObject go;
                    if (!resources.list.TryGetValue(id, out go) || go == null || (interactive.Contains(id) && go.GetComponentInChildren<Interactable>(true) == null))
                    {
                        gone.Add(id);
                        continue;
                    }
                    var hitable = go.GetComponent<Hitable>();
                    if (hitable != null && hitable.hp > 0 && hitable.hp < hitable.maxHp) hurt.Add(new KeyValuePair<int, int>(id, hitable.hp));
                }
                List(w, gone, id => w.Write(id));
                List(w, hurt, pair => { w.Write(pair.Key); w.Write(pair.Value); });
            });
            Section(world, "buildings", w =>
            {
                var list = new List<KeyValuePair<int, GameObject>>();
                foreach (KeyValuePair<int, GameObject> entry in resources.builds) if (entry.Value != null && builds.ContainsKey(entry.Key)) list.Add(entry);
                List(w, list, entry =>
                {
                    Build build = builds[entry.Key];
                    var hitable = entry.Value.GetComponent<Hitable>();
                    w.Write(entry.Key);
                    w.Write(build.Item);
                    Put(w, entry.Value.transform.position);
                    w.Write(build.Rotation);
                    w.Write(hitable != null ? hitable.hp : 0);
                });
            });
            Section(world, "chests", w =>
            {
                var list = new List<KeyValuePair<int, Chest>>();
                foreach (KeyValuePair<int, Chest> entry in ChestManager.Instance.chests) if (entry.Value != null && entry.Value.cells != null) list.Add(entry);
                List(w, list, entry =>
                {
                    w.Write(entry.Key);
                    w.Write(entry.Value.inUse);
                    w.Write(entry.Value.cells.Length);
                    foreach (InventoryItem item in entry.Value.cells)
                    {
                        w.Write(item != null ? item.id : -1);
                        w.Write(item != null ? item.amount : 0);
                    }
                    w.Write(Progress(entry.Value));
                });
            });
            Section(world, "ship", w =>
            {
                Boat boat = Boat.Instance;
                w.Write((int)boat.status);
                w.Write(boatGems(boat));
                var done = new List<int>();
                Component[] parts = boatParts(boat);
                if (parts != null) foreach (Component part in parts) if (!ReferenceEquals(part, null) && part == null) done.Add(((RepairInteract)part).GetId());
                List(w, done, id => w.Write(id));
            });
            Section(world, "items", w =>
            {
                var list = new List<KeyValuePair<int, Item>>();
                foreach (KeyValuePair<int, GameObject> entry in ItemManager.Instance.list)
                {
                    Item item = entry.Value != null ? entry.Value.GetComponent<Item>() : null;
                    if (item != null && (item.powerup != null || item.item != null)) list.Add(new KeyValuePair<int, Item>(entry.Key, item));
                }
                List(w, list, entry =>
                {
                    bool powerup = entry.Value.powerup != null;
                    w.Write(entry.Key);
                    w.Write(powerup);
                    w.Write(powerup ? entry.Value.powerup.id : entry.Value.item.id);
                    w.Write(powerup ? 1 : entry.Value.item.amount);
                    Put(w, entry.Value.transform.position);
                });
            });
            Section(world, "mobs", w =>
            {
                var list = new List<KeyValuePair<int, Mob>>();
                foreach (KeyValuePair<int, Mob> entry in MobManager.Instance.mobs)
                    if (entry.Value != null && entry.Value.hitable != null && entry.Value.hitable.hp > 0 && spawns.ContainsKey(entry.Key)) list.Add(entry);
                List(w, list, entry =>
                {
                    Spawn spawn = spawns[entry.Key];
                    w.Write(entry.Key);
                    w.Write(spawn.Type);
                    Put(w, entry.Value.transform.position);
                    w.Write(spawn.Multiplier);
                    w.Write(spawn.BossMultiplier);
                    w.Write(spawn.Boss);
                    w.Write(spawn.Guardian);
                    w.Write(entry.Value.hitable.hp);
                    w.Write(entry.Value.hitable.maxHp);
                });
            });
            // Animals and plants that belong to a place on the island and grow back there.
            Section(world, "zones", w =>
            {
                var plants = new Dictionary<GameObject, int>();
                foreach (KeyValuePair<int, GameObject> entry in resources.list) if (entry.Value != null && !generated.Contains(entry.Key)) plants[entry.Value] = entry.Key;
                var list = new List<Action>();
                foreach (KeyValuePair<int, SpawnZone> zone in MobZoneManager.Instance.zones)
                {
                    if (zone.Value == null || zone.Value.entities == null) continue;
                    foreach (GameObject entity in zone.Value.entities)
                    {
                        if (entity == null) continue;
                        Mob mob = entity.GetComponent<Mob>();
                        int id, type;
                        if (mob != null)
                        {
                            if (mob.hitable == null || mob.hitable.hp <= 0) continue;
                            id = mob.GetId();
                            type = mob.mobType.id;
                        }
                        else
                        {
                            var pickup = entity.GetComponentInChildren<PickupInteract>(true);
                            if (pickup == null || pickup.item == null || !plants.TryGetValue(entity, out id)) continue;
                            type = pickup.item.id;
                        }
                        int zoneId = zone.Key;
                        GameObject body = entity;
                        list.Add(() =>
                        {
                            w.Write(zoneId);
                            w.Write(id);
                            w.Write(type);
                            w.Write(mob != null);
                            Put(w, body.transform.position);
                            w.Write(body.activeSelf);
                            w.Write(mob != null ? mob.hitable.hp : 0);
                            w.Write(mob != null ? mob.hitable.maxHp : 0);
                        });
                    }
                }
                List(w, list, write => write());
            });
            Section(world, "shrines", w =>
            {
                var list = new List<KeyValuePair<int, int[]>>();
                foreach (int id in generated)
                {
                    GameObject go;
                    ShrineInteractable shrine = resources.list.TryGetValue(id, out go) && go != null ? go.GetComponentInChildren<ShrineInteractable>(true) : null;
                    if (shrine != null && shrine.started && shrineMobs(shrine) != null) list.Add(new KeyValuePair<int, int[]>(id, shrineMobs(shrine)));
                }
                List(w, list, entry => { w.Write(entry.Key); List(w, entry.Value, mob => w.Write(mob)); });
            });
            Section(world, "players", w =>
            {
                var list = new List<PlayerManager>();
                foreach (PlayerManager player in GameManager.players.Values) if (player != null && player.id != forClient) list.Add(player);
                List(w, list, player =>
                {
                    w.Write(player.id);
                    w.Write(player.dead);
                    Client client;
                    int[] armor = Server.clients.TryGetValue(player.id, out client) && client != null && client.player != null ? client.player.armor : new int[0];
                    List(w, armor, piece => w.Write(piece));
                    bool host = player.id == LocalClient.instance.myId;
                    w.Write(player.onlinePlayer != null ? player.onlinePlayer.currentWeaponId
                        : host && Hotbar.Instance != null && Hotbar.Instance.currentItem != null ? Hotbar.Instance.currentItem.id : -1);
                    w.Write(player.onlinePlayer != null ? player.onlinePlayer.hpRatio
                        : host ? PlayerStatus.Instance.HpAndShield() / Mathf.Max(1f, PlayerStatus.Instance.MaxHpAndShield()) : 1f);
                });
            });
            Section(world, "graves", w =>
            {
                List(w, Graves(id => id != forClient), entry =>
                {
                    w.Write(entry.Key);
                    w.Write(entry.Value.playerId);
                    w.Write(entry.Value.timeLeft);
                    Put(w, entry.Value.transform.parent.position);
                });
            });
        }

        /// <summary>Graves of the players the filter accepts, by object id.</summary>
        public static List<KeyValuePair<int, GraveInteract>> Graves(Func<int, bool> player)
        {
            var list = new List<KeyValuePair<int, GraveInteract>>();
            foreach (KeyValuePair<int, GameObject> entry in ResourceManager.Instance.list)
            {
                if (generated.Contains(entry.Key) || entry.Value == null) continue;
                var grave = entry.Value.GetComponentInChildren<GraveInteract>();
                if (grave != null && player(grave.playerId)) list.Add(new KeyValuePair<int, GraveInteract>(entry.Key, grave));
            }
            return list;
        }

        private static Traverse Working(Chest chest)
        {
            if (!(chest is FurnaceSync) && !(chest is CauldronSync)) return null;
            Traverse work = Traverse.Create(chest);
            return work.Field("processing").GetValue<bool>() ? work : null;
        }

        private static float Progress(Chest chest)
        {
            Traverse work = Working(chest);
            return work != null ? work.Field("currentProcessTime").GetValue<float>() : -1f;
        }

        // ---------------------------------------------------------------- the player who came back

        /// <summary>
        /// Changes the freshly built island into the host's. Done at once when the message arrives, so that everything the
        /// host sends afterwards finds the objects it talks about. Returns the part that has to wait for a frame.
        /// </summary>
        public static IEnumerator Read(BinaryReader world)
        {
            ResourceManager resources = ResourceManager.Instance;
            var chests = new List<KeyValuePair<Chest, float>>();
            var health = new List<KeyValuePair<Mob, KeyValuePair<int, int>>>();
            Section(world, "clock", r =>
            {
                int day = r.ReadInt32();
                DayCycle.time = r.ReadSingle();
                AccessTools.PropertySetter(typeof(DayCycle), "totalTime").Invoke(null, new object[] { r.ReadSingle() });
                if (GameManager.instance.currentDay != day) GameManager.instance.UpdateDay(day);
            });
            Section(world, "resources", r =>
            {
                int end = r.ReadInt32();
                if (end != generatedEnd)
                    Plugin.Log.LogWarning("The island was built differently here (" + generatedEnd + " instead of " + end + " objects). Does everybody use the same mods and settings?");
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32();
                    GameObject go;
                    if (!generated.Contains(id) || !resources.list.TryGetValue(id, out go)) continue;
                    resources.list.Remove(id);
                    resources.builds.Remove(id);
                    if (go != null) Object.Destroy(go);
                }
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32(), hp = r.ReadInt32();
                    GameObject go;
                    Hitable hitable = resources.list.TryGetValue(id, out go) && go != null ? go.GetComponent<Hitable>() : null;
                    if (hitable != null) hitable.hp = hp;
                }
            });
            Section(world, "buildings", r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32(), item = r.ReadInt32();
                    Vector3 place = Vec(r);
                    int rotation = r.ReadInt32(), hp = r.ReadInt32();
                    InventoryItem template;
                    if (resources.list.ContainsKey(id) || !ItemManager.Instance.allItems.TryGetValue(item, out template) || template == null || template.prefab == null) continue;
                    GameObject built = BuildManager.Instance.BuildItem(-1, item, id, place, rotation);
                    Hitable hitable = built != null ? built.GetComponent<Hitable>() : null;
                    if (hitable != null && hp > 0) hitable.hp = hp;
                }
            });
            Section(world, "chests", r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32();
                    bool used = r.ReadBoolean();
                    var cells = new InventoryItem[r.ReadInt32()];
                    for (int i = 0; i < cells.Length; i++)
                    {
                        int item = r.ReadInt32(), amount = r.ReadInt32();
                        InventoryItem template;
                        if (item < 0 || !ItemManager.Instance.allItems.TryGetValue(item, out template)) continue;
                        cells[i] = ScriptableObject.CreateInstance<InventoryItem>();
                        cells[i].Copy(template, amount);
                    }
                    float progress = r.ReadSingle();
                    Chest chest;
                    if (!ChestManager.Instance.chests.TryGetValue(id, out chest) || chest == null) continue;
                    chest.cells = cells;
                    chest.inUse = used;
                    chests.Add(new KeyValuePair<Chest, float>(chest, progress));
                }
            });
            Section(world, "ship", r =>
            {
                Boat boat = Boat.Instance;
                var status = (Boat.BoatStatus)r.ReadInt32();
                if (status >= Boat.BoatStatus.Marked && boat.status == Boat.BoatStatus.Hidden) boat.MarkShip();
                if (status >= Boat.BoatStatus.Found && boat.status < Boat.BoatStatus.Found) boat.FindShip();
                if (r.ReadBoolean() && !boatGems(boat)) AccessTools.Method(typeof(Boat), "MarkGems").Invoke(boat, null);
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    GameObject go;
                    RepairInteract part = resources.list.TryGetValue(r.ReadInt32(), out go) && go != null ? go.GetComponent<RepairInteract>() : null;
                    if (part != null) Repair(part);
                }
            });
            Section(world, "items", r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32();
                    bool powerup = r.ReadBoolean();
                    int item = r.ReadInt32(), amount = r.ReadInt32();
                    Vector3 place = Vec(r);
                    if (ItemManager.Instance.list.ContainsKey(id)) continue;
                    if (powerup) ItemManager.Instance.DropPowerupAtPosition(item, place, id);
                    else ItemManager.Instance.DropItemAtPosition(item, amount, place, id);
                }
            });
            Section(world, "mobs", r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32(), type = r.ReadInt32();
                    Vector3 place = Vec(r);
                    float multiplier = r.ReadSingle(), bossMultiplier = r.ReadSingle();
                    int boss = r.ReadInt32(), guardian = r.ReadInt32(), hp = r.ReadInt32(), maxHp = r.ReadInt32();
                    if (!MobManager.Instance.mobs.ContainsKey(id)) MobSpawner.Instance.SpawnMob(place, type, id, multiplier, bossMultiplier, (Mob.BossType)boss, guardian);
                    Mob mob;
                    if (MobManager.Instance.mobs.TryGetValue(id, out mob) && mob != null) health.Add(new KeyValuePair<Mob, KeyValuePair<int, int>>(mob, new KeyValuePair<int, int>(hp, maxHp)));
                }
            });
            Section(world, "zones", r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int zoneId = r.ReadInt32(), id = r.ReadInt32(), type = r.ReadInt32();
                    bool animal = r.ReadBoolean();
                    Vector3 place = Vec(r);
                    bool shown = r.ReadBoolean();
                    int hp = r.ReadInt32(), maxHp = r.ReadInt32();
                    SpawnZone zone;
                    if (!MobZoneManager.Instance.zones.TryGetValue(zoneId, out zone) || zone == null) continue;
                    if (animal ? MobManager.Instance.mobs.ContainsKey(id) : resources.list.ContainsKey(id)) continue;
                    GameObject entity = zone.LocalSpawnEntity(place, type, id, zoneId);
                    if (entity == null) continue;
                    Mob mob = animal ? entity.GetComponent<Mob>() : null;
                    if (mob != null) health.Add(new KeyValuePair<Mob, KeyValuePair<int, int>>(mob, new KeyValuePair<int, int>(hp, maxHp)));
                    if (!shown) entity.SetActive(false);
                }
            });
            Section(world, "shrines", r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32();
                    var mobs = new int[r.ReadInt32()];
                    for (int i = 0; i < mobs.Length; i++) mobs[i] = r.ReadInt32();
                    GameObject go;
                    ShrineInteractable shrine = resources.list.TryGetValue(id, out go) && go != null ? go.GetComponentInChildren<ShrineInteractable>(true) : null;
                    if (shrine != null && !shrine.started) shrine.StartShrine(mobs);
                }
            });
            var players = new List<Action>();
            Section(world, "players", r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32();
                    bool dead = r.ReadBoolean();
                    var armor = new int[r.ReadInt32()];
                    for (int i = 0; i < armor.Length; i++) armor[i] = r.ReadInt32();
                    int weapon = r.ReadInt32();
                    float hp = r.ReadSingle();
                    PlayerManager player;
                    if (!GameManager.players.TryGetValue(id, out player) || player == null) continue;
                    if (dead)
                    {
                        player.dead = true;
                        player.gameObject.SetActive(false);
                    }
                    PlayerManager other = player;
                    players.Add(() =>
                    {
                        if (other == null || other.onlinePlayer == null) return;
                        for (int i = 0; i < armor.Length; i++) other.SetArmor(i, armor[i]);
                        other.onlinePlayer.UpdateWeapon(weapon);
                        other.SetHpRatio(hp);
                    });
                }
            });
            Section(world, "graves", r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    int id = r.ReadInt32(), player = r.ReadInt32();
                    float left = r.ReadSingle();
                    Vector3 place = Vec(r);
                    if (!GameManager.players.ContainsKey(player) || resources.list.ContainsKey(id)) continue;
                    GameManager.instance.SpawnGrave(place, player, id);
                    resources.list[id].GetComponentInChildren<GraveInteract>().SetTime(left);
                }
            });
            return Later(chests, health, players);
        }

        // New furnaces, mobs and players set themselves up in their first frame and would overwrite these values.
        private static IEnumerator Later(List<KeyValuePair<Chest, float>> chests, List<KeyValuePair<Mob, KeyValuePair<int, int>>> health, List<Action> players)
        {
            yield return null;
            foreach (KeyValuePair<Mob, KeyValuePair<int, int>> entry in health)
                if (entry.Key != null && entry.Key.hitable != null)
                {
                    entry.Key.hitable.maxHp = entry.Value.Value;
                    entry.Key.hitable.hp = entry.Value.Key;
                }
            yield return null;
            foreach (KeyValuePair<Chest, float> entry in chests)
            {
                if (entry.Key == null) continue;
                try
                {
                    entry.Key.UpdateCraftables();
                    if (entry.Value > 0f && Working(entry.Key) != null) Working(entry.Key).Field("currentProcessTime").SetValue(entry.Value);
                }
                catch (Exception e) { Plugin.Log.LogWarning("World sync, chest contents: " + e.Message); }
            }
            foreach (Action show in players)
            {
                try { show(); }
                catch (Exception e) { Plugin.Log.LogWarning("World sync, look of a player: " + e.Message); }
            }
        }

        // The same as RepairInteract.AllExecute, without effect and sound.
        private static void Repair(RepairInteract part)
        {
            if (part.replace)
            {
                if (part.fixedObject != null) part.fixedObject.SetActive(true);
                part.gameObject.SetActive(false);
            }
            else
            {
                var look = part.GetComponent<MeshRenderer>();
                if (look != null)
                {
                    if (part.fixedMaterial != null) look.material = part.fixedMaterial;
                    look.shadowCastingMode = ShadowCastingMode.On;
                }
                part.gameObject.layer = LayerMask.NameToLayer("Object");
                foreach (Collider collider in part.GetComponents<Collider>())
                {
                    if (collider.isTrigger) Object.Destroy(collider);
                    else collider.enabled = true;
                }
            }
            if (part.toActive != null) foreach (GameObject go in part.toActive) if (go != null) go.SetActive(true);
            if (part.toInactive != null) foreach (GameObject go in part.toInactive) if (go != null) go.SetActive(false);
            Object.Destroy(part);
        }
    }
}
