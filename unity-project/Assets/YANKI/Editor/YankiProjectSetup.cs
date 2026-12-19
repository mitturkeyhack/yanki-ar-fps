#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;
using Yanki.Core;

namespace Yanki.EditorTools
{
    /// <summary>
    /// Unity üst menüsünden tek tıkla (YANKI -> 1. Tüm 8 PUBG Silahını Oluştur)
    /// 8 gerçekçi silah yapılandırmasını (AR-7/M416, AK-47M/AKM, SC-16/SCAR-L, V-9/UMP45,
    /// VX-45/Vector, K-12/S12K, SR-98/Kar98k, P-18/Glock-18) oluşturup .glb modellerine bağlar.
    /// </summary>
    public static class YankiProjectSetup
    {
        private const string ConfigFolder = "Assets/YANKI/Resources/Weapons";

        [MenuItem("YANKI/1. Tüm 8 PUBG Silahını Oluştur")]
        public static void CreateArsenalConfigs()
        {
            Directory.CreateDirectory(ConfigFolder);

            CreateWeapon("ar7", "AR-7", "M416 / Taktik Karabina", WeaponCategory.AssaultRifle, FireMode.FullAuto,
                74, 82, 74, 78, 34f, 660f, 30, 120, 1.85f, 48f, 1, 0.040f, 2.1f, "Assets/YANKI/Models/Weapons/ar7_yanki.glb");

            CreateWeapon("akm", "AK-47M", "AKM / 7.62 Ağır Taarruz", WeaponCategory.AssaultRifle, FireMode.FullAuto,
                88, 66, 54, 78, 44f, 580f, 30, 120, 2.05f, 50f, 1, 0.056f, 3.1f, "Assets/YANKI/Models/Weapons/akm_yanki.glb");

            CreateWeapon("scar", "SC-16", "SCAR-L / Modüler Taarruz", WeaponCategory.AssaultRifle, FireMode.FullAuto,
                76, 74, 80, 80, 35f, 620f, 30, 120, 1.90f, 52f, 1, 0.036f, 1.85f, "Assets/YANKI/Models/Weapons/scar_yanki.glb");

            CreateWeapon("v9", "V-9", "UMP45 / Susturuculu SMG", WeaponCategory.SMG, FireMode.FullAuto,
                58, 86, 86, 52, 26f, 740f, 32, 160, 1.45f, 30f, 1, 0.026f, 1.3f, "Assets/YANKI/Models/Weapons/v9_yanki.glb");

            CreateWeapon("vx45", "VX-45", "KRISS Vector / Ultra Hızlı SMG", WeaponCategory.SMG, FireMode.FullAuto,
                52, 99, 82, 44, 21f, 1080f, 33, 165, 1.35f, 25f, 1, 0.022f, 1.15f, "Assets/YANKI/Models/Weapons/vx45_yanki.glb");

            CreateWeapon("k12", "K-12", "S12K / Taktik Pompalı", WeaponCategory.Shotgun, FireMode.SemiAuto,
                96, 44, 52, 34, 96f, 165f, 8, 40, 2.15f, 18f, 8, 0.078f, 4.4f, "Assets/YANKI/Models/Weapons/k12_yanki.glb");

            CreateWeapon("sr98", "SR-98", "Kar98k / 8x Keskin Nişancı", WeaponCategory.SniperRifle, FireMode.BoltAction,
                98, 28, 72, 98, 86f, 45f, 5, 30, 2.40f, 95f, 1, 0.085f, 4.8f, "Assets/YANKI/Models/Weapons/sr98_yanki.glb");

            CreateWeapon("p18", "P-18", "Glock-18 / Taktik Tabanca", WeaponCategory.Pistol, FireMode.FullAuto,
                46, 88, 84, 36, 22f, 820f, 17, 68, 1.20f, 24f, 1, 0.024f, 1.5f, "Assets/YANKI/Models/Weapons/p18_yanki.glb");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[YANKI] Tüm 8 PUBG-sınıfı silah ScriptableObject varlığı oluşturuldu -> " + ConfigFolder);
        }

        private static void CreateWeapon(
            string id, string display, string platform, WeaponCategory cat, FireMode mode,
            int sDmg, int sRate, int sCtrl, int sRng,
            float dmg, float rpm, int mag, int reserve, float reload, float rangeM,
            int pellets, float kick, float pitch, string glbPath)
        {
            string assetPath = $"{ConfigFolder}/Weapon_{id.ToUpperInvariant()}.asset";
            var cfg = AssetDatabase.LoadAssetAtPath<WeaponConfig>(assetPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<WeaponConfig>();
                AssetDatabase.CreateAsset(cfg, assetPath);
            }

            cfg.weaponId = id;
            cfg.displayName = display;
            cfg.platformReference = platform;
            cfg.category = cat;
            cfg.fireMode = mode;
            cfg.statDamage = sDmg;
            cfg.statFireRate = sRate;
            cfg.statControl = sCtrl;
            cfg.statRange = sRng;
            cfg.baseDamage = dmg;
            cfg.roundsPerMinute = rpm;
            cfg.magazineSize = mag;
            cfg.maxReserveAmmo = reserve;
            cfg.reloadDuration = reload;
            cfg.effectiveRangeMeters = rangeM;
            cfg.pelletsPerShot = pellets;
            cfg.recoilKickBack = kick;
            cfg.recoilPitchUp = pitch;
            cfg.weaponPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(glbPath);
            EditorUtility.SetDirty(cfg);
        }
    }
}
#endif
