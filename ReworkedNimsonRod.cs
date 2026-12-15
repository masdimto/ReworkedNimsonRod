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
        public override Version Version => new Version(1, 4, 0);
        public override string Author => "CustomPlugin";
        public override string Description => "Nimbus Rod menyambar Magnet Sphere Bolt setiap 10x hit hujan per musuh, dan Crimson Rod memberikan Blood Bleed DoT.";

        // Menghitung jumlah hit hujan Nimbus Rod per musuh: <npcIndex, hitCount>
        private Dictionary<int, int> nimbusHitCounter = new Dictionary<int, int>();

        // Menyimpan status bleed Crimson Rod per musuh: <npcIndex, sisaTickBleed>
        private Dictionary<int, int> crimsonBleedTimers = new Dictionary<int, int>();
        private int dotTickCounter = 0;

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

            // Cari awan aktif (Nimbus = 238, Crimson = 244) milik pemain di atas musuh
            Projectile activeCloud = FindPlayerCloudAboveNpc(ownerIdx, args.Npc);
            if (activeCloud == null)
                return;

            bool isHoldingSameRod = args.Player.HeldItem != null &&
                ((activeCloud.type == 238 && args.Player.HeldItem.type == ItemID.NimbusRod) ||
                 (activeCloud.type == 244 && args.Player.HeldItem.type == ItemID.CrimsonRod));

            if (!isHoldingSameRod && !IsRainDamageRange(activeCloud.type, args.Damage))
                return;

            // 1. Jika awan adalah Crimson Rod (244) -> berikan Blood Bleed DoT nyata (5 detik = 300 ticks) + visual Blood Butchered
            if (activeCloud.type == 244)
            {
                args.Npc.AddBuff(320, 300);
                NetMessage.SendData(54, -1, -1, null, npcIdx);
                crimsonBleedTimers[npcIdx] = 300;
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
                    SpawnMagnetBoltFromCloud(activeCloud, args.Npc, args.Player);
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

                    if (dx <= 85f && dy >= -20f && dy <= 1000f)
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

        private void SpawnMagnetBoltFromCloud(Projectile cloud, NPC target, Player owner)
        {
            Vector2 startPos = cloud.Center;
            Vector2 direction = target.Center - startPos;
            if (direction == Vector2.Zero)
                direction = Vector2.UnitY;

            Vector2 velocity = Vector2.Normalize(direction) * 16f;
            int boltDamage = 45; // Seimbang dengan base damage Nimbus Rod (30)

            // ai[0] = target.whoAmI wajib diisi untuk MagnetSphereBolt (ID 255) agar mengunci dan menampilkan sinar petir ke target
            int projIdx = Projectile.NewProjectile(
                Projectile.GetNoneSource(),
                startPos.X,
                startPos.Y,
                velocity.X,
                velocity.Y,
                255, // ProjectileID.MagnetSphereBolt
                boltDamage,
                2f,
                owner.whoAmI,
                target.whoAmI,
                0f
            );

            if (projIdx >= 0 && projIdx < Main.maxProjectiles)
            {
                Main.projectile[projIdx].friendly = true;
                Main.projectile[projIdx].hostile = false;
                Main.projectile[projIdx].magic = true;
                NetMessage.SendData(27, -1, -1, null, projIdx); // Packet 27 = ProjectileNew
            }

            // Pastikan damage petir langsung masuk ke target meskipun proyektil bergerak sangat cepat di server
            if (target.active && !target.dontTakeDamage)
            {
                target.StrikeNPC(boltDamage, 2f, direction.X >= 0 ? 1 : -1, false, false, false);
                NetMessage.SendData((int)PacketTypes.NpcUpdate, -1, -1, null, target.whoAmI);
            }
        }

        private void OnGameUpdate(EventArgs args)
        {
            // 1. Bersihkan counter hit Nimbus untuk NPC yang sudah mati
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

            // 2. Proses DoT berdarah nyata untuk Crimson Rod setiap 1 detik (60 ticks)
            if (crimsonBleedTimers.Count > 0)
            {
                dotTickCounter++;
                bool applyDamageThisTick = (dotTickCounter >= 60);
                if (applyDamageThisTick)
                    dotTickCounter = 0;

                var bleedKeys = new List<int>(crimsonBleedTimers.Keys);
                foreach (int npcIdx in bleedKeys)
                {
                    if (npcIdx < 0 || npcIdx >= Main.maxNPCs || !Main.npc[npcIdx].active)
                    {
                        crimsonBleedTimers.Remove(npcIdx);
                        continue;
                    }

                    if (applyDamageThisTick)
                    {
                        NPC npc = Main.npc[npcIdx];
                        if (!npc.dontTakeDamage && npc.life > 0)
                        {
                            int bleedDamage = 5; // 5 DPS berdarah (seimbang dengan Blood Butchered)
                            npc.life -= bleedDamage;
                            if (npc.life <= 0)
                            {
                                npc.life = 0;
                                npc.checkDead();
                            }
                            else
                            {
                                NetMessage.SendData((int)PacketTypes.NpcUpdate, -1, -1, null, npcIdx);
                            }

                            // Tampilkan angka damage DoT merah di atas musuh
                            CombatText.NewText(npc.getRect(), new Color(220, 30, 30), bleedDamage, false, true);
                        }
                    }

                    crimsonBleedTimers[npcIdx]--;
                    if (crimsonBleedTimers[npcIdx] <= 0)
                    {
                        crimsonBleedTimers.Remove(npcIdx);
                    }
                }
            }
        }
    }
}
