using UnityEngine;

namespace Yanki.Core
{
    public enum WeaponCategory
    {
        AssaultRifle,
        SMG,
        Shotgun,
        SniperRifle,
        Pistol
    }

    public enum WeaponSkinStyle
    {
        YankiTactical,      // Mat koyu gunmetal + YANKI turuncu şerit + dalga logosu
        PrintstreamPearl,   // Sedefli mat beyaz + karbon siyah + yanardöner yansıma
        ObsidianGold        // Siyah titanyum + fırçalanmış altın detaylar
    }

    public enum FireMode
    {
        FullAuto,
        SemiAuto,
        BoltAction
    }

    /// <summary>
    /// PUBG seviyesinde gerçekçi silah balistiği, geri tepme eğrisi, ADS hizalaması
    /// ve PBR .glb/.fbx prefab bağlantısını tutan veri varlığı.
    /// </summary>
    [CreateAssetMenu(fileName = "NewWeaponConfig", menuName = "YANKI/Weapon Config")]
    public class WeaponConfig : ScriptableObject
    {
        [Header("Kimlik & Sınıf")]
        public string weaponId = "ar7";
        public string displayName = "AR-7";
        public string platformReference = "M416 / Taktik Karabina";
        public WeaponCategory category = WeaponCategory.AssaultRifle;
        public FireMode fireMode = FireMode.FullAuto;

        [Header("3D Model & Görsel (PUBG / AAA PBR .glb veya .fbx)")]
        public GameObject weaponPrefab;
        public WeaponSkinStyle defaultSkin = WeaponSkinStyle.PrintstreamPearl;
        public Sprite silhouetteIcon;

        [Header("Silahlık İstatistikleri (0 - 100 UI Barları)")]
        [Range(0, 100)] public int statDamage = 74;
        [Range(0, 100)] public int statFireRate = 82;
        [Range(0, 100)] public int statControl = 68;
        [Range(0, 100)] public int statRange = 76;

        [Header("Gerçekçi Balistik & Hasar")]
        public float baseDamage = 34f;
        public float headshotMultiplier = 2.2f;
        public float limbMultiplier = 0.75f;
        public float roundsPerMinute = 660f;
        public int magazineSize = 30;
        public int maxReserveAmmo = 120;
        public float reloadDuration = 1.85f;
        public float effectiveRangeMeters = 45f;
        public int pelletsPerShot = 1; // K-12 Pompalı için 8 saçma

        [Header("Prosedürel Geri Tepme (Spring-Damper)")]
        public float recoilKickBack = 0.042f;
        public float recoilPitchUp = 2.4f;
        public float recoilYawJitter = 0.65f;
        public float hipSpreadDegrees = 2.2f;
        public float adsSpreadDegrees = 0.35f;

        [Header("1. Şahıs & ADS Pozisyonu")]
        public Vector3 hipLocalPosition = new Vector3(0.14f, -0.15f, 0.36f);
        public Vector3 adsLocalPosition = new Vector3(0.0f, -0.075f, 0.25f);
        public float adsFieldOfView = 42f;
        public float adsTransitionSpeed = 14f;

        [Header("Ses & Efektler")]
        public AudioClip fireClip;
        public AudioClip reloadClip;
        public AudioClip emptyClickClip;
        public GameObject muzzleFlashPrefab;

        public float SecondsPerShot => 60f / Mathf.Max(1f, roundsPerMinute);
    }
}
