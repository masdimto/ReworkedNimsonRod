using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using TerrariaApi.Server;
using TShockAPI;

namespace CloudRodBuffPlugin
{
    [ApiVersion(2, 1)]
    public class CloudRodBuff : TerrariaPlugin
    {
        public override string Name => "CloudRodBuff";
        public override Version Version => new Version(1, 3, 1);
        public override string Author => "CustomPlugin";
        public override string Description => "Nimbus Rod menembakkan Magnet Sphere Bolt setiap 10x hit hujan per musuh, dan Crimson Rod memberikan debuff Blood Butchered.";

        // Menghitung jumlah hit hujan Nimbus Rod per musuh: <npcIndex, hitCount>
        private Dictionary<int, int> nimbusHitCounter = new Dictionary<int, int>();

        // Jumlah hit hujan Nimbus Rod untuk memicu 1 tembakan petir per musuh
        private const int HitsRequiredForLightning = 10;

        public CloudRodBuff(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.NpcStrike.Register(this, OnNpcStrike);
            ServerApi.Hooks.GameUpdate.Register(this, OnGameUpdate);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ServerApi.Hooks.NpcStrike.Deregister(this, OnNpcStrike);
                ServerApi.Hooks.GameUpdate.Deregister(this, OnGameUpdate);
            }
            base.Dispose(disposing);
        }

        private void OnNpcStrike(NpcStrikeEventArgs args)
        {
            if (args.Handled || args.Player == null || args.Npc == null || !args.Npc.active)
                return;

            int ownerIdx = args.Player.whoAmI;
            int npcIdx = args.Npc.whoAmI;

            // Cari awan aktif (Nimbus = 238, Crimson = 244) milik pemain di atas musuh
            Projectile activeCloud = FindPlayerCloudAboveNpc(ownerIdx, args.Npc);
            if (activeCloud == null)
                return;

            // Cek apakah pemain sedang memegang rod yang sesuai, ATAU damage masuk dalam rentang damage tetesan hujan
            bool isHoldingSameRod = args.Player.HeldItem != null &&
                ((activeCloud.type == 238 && args.Player.HeldItem.type == ItemID.NimbusRod) ||
                 (activeCloud.type == 244 && args.Player.HeldItem.type == ItemID.CrimsonRod));

            if (!isHoldingSameRod && !IsRainDamageRange(activeCloud.type, args.Damage))
                return;

            // 1. Jika awan adalah Crimson Rod (244) -> berikan debuff Blood Butchered (ID 320) selama 6 detik
            if (activeCloud.type == 244)
            {
                args.Npc.AddBuff(320, 360);
                // Kirim paket NpcBuffs (Packet 54) agar visual percikan darah langsung muncul di client
                NetMessage.SendData(54, -1, -1, null, npcIdx);
                return;
            }

            // 2. Jika awan adalah Nimbus Rod (238) -> hitung hit per musuh (setiap 10x hit memicu petir)
            if (activeCloud.type == 238)
            {
                if (!nimbusHitCounter.ContainsKey(npcIdx))
                    nimbusHitCounter[npcIdx] = 0;

                nimbusHitCounter[npcIdx]++;

                if (nimbusHitCounter[npcIdx] >= HitsRequiredForLightning)
                {
                    nimbusHitCounter[npcIdx] = 0;
                    SpawnMagnetBoltFromCloud(activeCloud, args.Npc, ownerIdx);
                }
            }
        }

        private Projectile FindPlayerCloudAboveNpc(int ownerIdx, NPC targetNpc)
        {
            Projectile bestCloud = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile proj = Main.projectile[i];
                if (!proj.active || proj.owner != ownerIdx)
                    continue;

                // 238 = RainCloudRaining (Nimbus Rod), 244 = BloodCloudRaining (Crimson Rod)
                if (proj.type == 238 || proj.type == 244)
                {
                    float dx = Math.Abs(proj.Center.X - targetNpc.Center.X);
                    float dy = targetNpc.Center.Y - proj.Center.Y;

                    if (dx <= 80f && dy >= -20f && dy <= 1000f)
                    {
                        if (dy < bestDist)
                        {
                            bestDist = dy;
                            bestCloud = proj;
                        }
                    }
                }
            }

            return bestCloud;
        }

        private bool IsRainDamageRange(int cloudType, int damage)
        {
            if (cloudType == 244) // Crimson Rod (base 12)
                return damage >= 1 && damage <= 55;
            if (cloudType == 238) // Nimbus Rod (base 30)
                return damage >= 10 && damage <= 125;
            return false;
        }

        private void SpawnMagnetBoltFromCloud(Projectile cloud, NPC target, int ownerIdx)
        {
            Vector2 startPos = cloud.Center;
            Vector2 direction = target.Center - startPos;
            if (direction == Vector2.Zero)
                direction = Vector2.UnitY;

            // MagnetSphereBolt (ID 255): petir biru elektrik dari Magnet Sphere
            Vector2 velocity = Vector2.Normalize(direction) * 14f;
            int boltDamage = 45; // Seimbang dengan base damage Nimbus Rod (30)

            int projIdx = Projectile.NewProjectile(
                Projectile.GetNoneSource(),
                startPos.X,
                startPos.Y,
                velocity.X,
                velocity.Y,
                255, // ProjectileID.MagnetSphereBolt
                boltDamage,
                2f,
                ownerIdx
            );

            if (projIdx >= 0 && projIdx < Main.maxProjectiles)
            {
                Main.projectile[projIdx].friendly = true;
                Main.projectile[projIdx].hostile = false;
                Main.projectile[projIdx].magic = true;
                NetMessage.SendData(27, -1, -1, null, projIdx); // Packet 27 = ProjectileNew
            }
        }

        private void OnGameUpdate(EventArgs args)
        {
            if (nimbusHitCounter.Count > 0)
            {
                var keys = new List<int>(nimbusHitCounter.Keys);
                foreach (int npcIdx in keys)
                {
                    if (npcIdx < 0 || npcIdx >= Main.maxNPCs || !Main.npc[npcIdx].active)
                    {
                        nimbusHitCounter.Remove(npcIdx);
                    }
                }
            }
        }
    }
}
