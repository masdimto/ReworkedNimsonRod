using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using TerrariaApi.Server;
using TShockAPI;

namespace CloudRodBuffPlugin
{
    [ApiVersion(2, 1)]
    public class CloudRodBuff : TerrariaPlugin
    {
        public override string Name => "CloudRodBuff";
        public override Version Version => new Version(1, 2, 0);
        public override string Author => "CustomPlugin";
        public override string Description => "Nimbus Rod menyambar petir setiap 10x hit hujan per musuh, dan Crimson Rod memberikan debuff Blood Butchered.";

        // Menghitung jumlah hit hujan Nimbus Rod per musuh: <npcIndex, hitCount>
        private Dictionary<int, int> nimbusHitCounter = new Dictionary<int, int>();

        // Jumlah hit hujan Nimbus Rod untuk memicu 1 sambaran petir per musuh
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

            // Cari awan aktif (Nimbus atau Crimson) milik pemain di atas musuh
            Projectile activeCloud = FindPlayerCloudAboveNpc(ownerIdx, args.Npc);
            if (activeCloud == null)
                return;

            bool isHoldingSameRod = args.Player.HeldItem != null &&
                ((activeCloud.type == ProjectileID.RainCloudRaining && args.Player.HeldItem.type == ItemID.NimbusRod) ||
                 (activeCloud.type == ProjectileID.BloodCloudRaining && args.Player.HeldItem.type == ItemID.CrimsonRod));

            if (!isHoldingSameRod && !IsRainDamageRange(activeCloud.type, args.Damage))
                return;

            // 1. Jika awan adalah Crimson Rod -> berikan debuff Blood Butchered (ID 320) selama 5 detik
            if (activeCloud.type == ProjectileID.BloodCloudRaining)
            {
                args.Npc.AddBuff(320, 300);
                return;
            }

            // 2. Jika awan adalah Nimbus Rod -> hitung hit per musuh (setiap 10x hit memicu petir)
            if (activeCloud.type == ProjectileID.RainCloudRaining)
            {
                if (!nimbusHitCounter.ContainsKey(npcIdx))
                    nimbusHitCounter[npcIdx] = 0;

                nimbusHitCounter[npcIdx]++;

                if (nimbusHitCounter[npcIdx] >= HitsRequiredForLightning)
                {
                    nimbusHitCounter[npcIdx] = 0;
                    SpawnLightningFromCloud(activeCloud, args.Npc, ownerIdx);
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

                if (proj.type == ProjectileID.RainCloudRaining || proj.type == ProjectileID.BloodCloudRaining)
                {
                    float dx = Math.Abs(proj.Center.X - targetNpc.Center.X);
                    float dy = targetNpc.Center.Y - proj.Center.Y;

                    if (dx <= 48f && dy >= 0f && dy <= 900f)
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
            if (cloudType == ProjectileID.BloodCloudRaining)
                return damage >= 5 && damage <= 35; // Base damage Crimson Rod = 12
            if (cloudType == ProjectileID.RainCloudRaining)
                return damage >= 15 && damage <= 85; // Base damage Nimbus Rod = 30
            return false;
        }

        private void SpawnLightningFromCloud(Projectile cloud, NPC target, int ownerIdx)
        {
            Vector2 startPos = cloud.Center;
            Vector2 direction = target.Center - startPos;
            float angle = (float)Math.Atan2(direction.Y, direction.X);
            Vector2 velocity = Vector2.Normalize(direction) * 14f;

            int lightningDamage = 65; // Damage petir Nimbus Rod
            float ai0 = angle;
            float ai1 = Main.rand.Next(100);

            int projIdx = Projectile.NewProjectile(
                new EntitySource_Misc("NimbusCloudLightning"),
                startPos.X,
                startPos.Y,
                velocity.X,
                velocity.Y,
                ProjectileID.CultistLightningOrbArc, // ID 466: Petir menyambar dari awan ke target
                lightningDamage,
                2f,
                ownerIdx,
                ai0,
                ai1
            );

            if (projIdx >= 0 && projIdx < Main.maxProjectiles)
            {
                Main.projectile[projIdx].friendly = true;
                Main.projectile[projIdx].hostile = false;
                Main.projectile[projIdx].DamageType = DamageClass.Magic;
                NetMessage.SendData((int)PacketTypes.ProjectileNew, -1, -1, null, projIdx);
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
