using System;
using System.Collections;
using UnityEngine;
using Yanki.Core;
using Yanki.AR;

namespace Yanki.Weapons
{
    /// <summary>
    /// AAA Mobil FPS Silah Kontrolcüsü:
    /// - Yaylı (Spring-Damper) gerçekçi geri tepme & namlu şahlanması
    /// - Jiroskop + nefes alma sallantısı (hip-fire vs ADS)
    /// - Holografik nişangah hizalaması (ADS) + FOV zoom
    /// - Printstream / YANKI kaplama materyali anlık değiştirme
    /// - Çoklu saçma (K-12) ve kurma/şarjör animasyonu desteği.
    /// </summary>
    public class FPSWeaponController : MonoBehaviour
    {
        [Header("Referanslar")]
        public Camera fpsCamera;
        public Transform weaponMount;
        public AudioSource audioSource;
        public TargetTrackerHUD targetTracker;
        public Material printstreamMaterial;
        public Material yankiTacticalMaterial;

        [Header("Silah Kadrosu (PUBG Tarzı Gerçekçi Cephanelik)")]
        public WeaponConfig[] arsenal;

        public WeaponConfig ActiveWeapon { get; private set; }
        public int CurrentMagAmmo { get; private set; }
        public int CurrentReserveAmmo { get; private set; }
        public bool IsAiming { get; private set; }
        public bool IsReloading { get; private set; }
        public WeaponSkinStyle ActiveSkin { get; private set; } = WeaponSkinStyle.PrintstreamPearl;

        public event Action<int, int, WeaponConfig> OnAmmoChanged;
        public event Action<bool> OnAdsChanged;
        public event Action<string> OnWeaponFired;

        private GameObject _spawnedModel;
        private Transform _boltTransform;
        private Transform _magTransform;
        private float _nextFireTime;
        private bool _triggerHeld;
        private float _baseFov = 60f;

        // Spring-Damper Recoil State
        private Vector3 _recoilPos;
        private Vector3 _recoilPosVel;
        private Vector3 _recoilRot;
        private Vector3 _recoilRotVel;
        private Vector3 _swayOffset;

        private void Start()
        {
            if (fpsCamera == null) fpsCamera = Camera.main;
            if (fpsCamera != null) _baseFov = fpsCamera.fieldOfView;
            if (arsenal != null && arsenal.Length > 0) EquipWeapon(0);
        }

        public void EquipWeapon(int index)
        {
            if (arsenal == null || index < 0 || index >= arsenal.Length) return;
            StopAllCoroutines();
            IsReloading = false;
            ActiveWeapon = arsenal[index];
            CurrentMagAmmo = ActiveWeapon.magazineSize;
            CurrentReserveAmmo = ActiveWeapon.maxReserveAmmo;

            if (_spawnedModel != null) Destroy(_spawnedModel);
            if (ActiveWeapon.weaponPrefab != null && weaponMount != null)
            {
                _spawnedModel = Instantiate(ActiveWeapon.weaponPrefab, weaponMount);
                _spawnedModel.transform.localPosition = Vector3.zero;
                _spawnedModel.transform.localRotation = Quaternion.identity;
                // Modüler Blender .glb parçalarını animasyon için bul
                _boltTransform = FindDeepChild(_spawnedModel.transform, "Bolt_Carrier");
                _magTransform = FindDeepChild(_spawnedModel.transform, "Magazine_30rd");
                ApplySkin(ActiveSkin);
            }

            OnAmmoChanged?.Invoke(CurrentMagAmmo, CurrentReserveAmmo, ActiveWeapon);
        }

        public void ToggleSkin()
        {
            ActiveSkin = ActiveSkin == WeaponSkinStyle.PrintstreamPearl
                ? WeaponSkinStyle.YankiTactical
                : WeaponSkinStyle.PrintstreamPearl;
            ApplySkin(ActiveSkin);
        }

        public void ApplySkin(WeaponSkinStyle style)
        {
            ActiveSkin = style;
            if (_spawnedModel == null) return;
            Material mat = style == WeaponSkinStyle.PrintstreamPearl ? printstreamMaterial : yankiTacticalMaterial;
            if (mat == null) return;

            foreach (var r in _spawnedModel.GetComponentsInChildren<Renderer>())
            {
                if (r.name.Contains("Optic_Reticle") || r.name.Contains("YANKI_Emblem")) continue;
                var mats = r.sharedMaterials;
                if (mats.Length > 0)
                {
                    mats[0] = mat;
                    r.sharedMaterials = mats;
                }
            }
        }

        public void SetTriggerHeld(bool held)
        {
            _triggerHeld = held;
            if (held && ActiveWeapon != null && ActiveWeapon.fireMode != FireMode.FullAuto)
                TryFireShot();
        }

        public void ToggleADS()
        {
            IsAiming = !IsAiming;
            OnAdsChanged?.Invoke(IsAiming);
        }

        public void RequestReload()
        {
            if (ActiveWeapon == null || IsReloading) return;
            if (CurrentMagAmmo >= ActiveWeapon.magazineSize || CurrentReserveAmmo <= 0) return;
            StartCoroutine(ReloadRoutine());
        }

        private void Update()
        {
            if (ActiveWeapon == null) return;

            if (_triggerHeld && ActiveWeapon.fireMode == FireMode.FullAuto)
                TryFireShot();

            UpdateProceduralMotion(Time.deltaTime);
        }

        private void TryFireShot()
        {
            if (IsReloading || Time.time < _nextFireTime) return;

            if (CurrentMagAmmo <= 0)
            {
                if (audioSource && ActiveWeapon.emptyClickClip)
                    audioSource.PlayOneShot(ActiveWeapon.emptyClickClip);
                RequestReload();
                return;
            }

            _nextFireTime = Time.time + ActiveWeapon.SecondsPerShot;
            CurrentMagAmmo--;
            OnAmmoChanged?.Invoke(CurrentMagAmmo, CurrentReserveAmmo, ActiveWeapon);
            OnWeaponFired?.Invoke(ActiveWeapon.weaponId);

            // Prosedürel Geri Tepme İtmesi
            float adsDamp = IsAiming ? 0.55f : 1.0f;
            _recoilPosVel += new Vector3(0f, 0.008f, -ActiveWeapon.recoilKickBack) * (14f * adsDamp);
            _recoilRotVel += new Vector3(
                -ActiveWeapon.recoilPitchUp * 18f * adsDamp,
                UnityEngine.Random.Range(-ActiveWeapon.recoilYawJitter, ActiveWeapon.recoilYawJitter) * 18f * adsDamp,
                UnityEngine.Random.Range(-1.2f, 1.2f) * 14f * adsDamp
            );

            // Ses + Dokunsal Titreşim (Mobile Haptics)
            if (audioSource && ActiveWeapon.fireClip)
                audioSource.PlayOneShot(ActiveWeapon.fireClip);
#if UNITY_IOS || UNITY_ANDROID
            Handheld.Vibrate();
#endif

            // AR Derinlik Oklüzyonlu Vuruş Kontrolü (K-12 için çoklu saçma destekli)
            if (targetTracker != null)
            {
                float spread = IsAiming ? ActiveWeapon.adsSpreadDegrees : ActiveWeapon.hipSpreadDegrees;
                targetTracker.EvaluateShot(ActiveWeapon, spread);
            }
        }

        private void UpdateProceduralMotion(float dt)
        {
            // Spring-damper sönümleme
            const float stiffness = 170f;
            const float damping = 18f;
            _recoilPosVel += (-stiffness * _recoilPos - damping * _recoilPosVel) * dt;
            _recoilPos += _recoilPosVel * dt;

            _recoilRotVel += (-stiffness * _recoilRot - damping * _recoilRotVel) * dt;
            _recoilRot += _recoilRotVel * dt;

            // Nefes alma + jiroskop yumuşak sallantısı
            float breathScale = IsAiming ? 0.0012f : 0.0045f;
            Vector3 breath = new Vector3(
                Mathf.Cos(Time.time * 1.4f) * breathScale,
                Mathf.Sin(Time.time * 2.5f) * breathScale,
                0f
            );

            Vector3 targetPos = IsAiming ? ActiveWeapon.adsLocalPosition : ActiveWeapon.hipLocalPosition;
            if (weaponMount != null)
            {
                weaponMount.localPosition = Vector3.Lerp(
                    weaponMount.localPosition,
                    targetPos + breath + _swayOffset + _recoilPos,
                    dt * ActiveWeapon.adsTransitionSpeed
                );
                weaponMount.localRotation = Quaternion.Slerp(
                    weaponMount.localRotation,
                    Quaternion.Euler(_recoilRot),
                    dt * 20f
                );
            }

            if (_boltTransform != null)
            {
                // Mekanik sürgü geri tepme hareketi
                _boltTransform.localPosition = new Vector3(Mathf.Clamp(_recoilPos.z * 1.4f, -0.06f, 0f), 0f, 0f);
            }

            if (fpsCamera != null)
            {
                float targetFov = IsAiming ? ActiveWeapon.adsFieldOfView : _baseFov;
                fpsCamera.fieldOfView = Mathf.Lerp(fpsCamera.fieldOfView, targetFov, dt * ActiveWeapon.adsTransitionSpeed);
            }
        }

        private IEnumerator ReloadRoutine()
        {
            IsReloading = true;
            if (audioSource && ActiveWeapon.reloadClip)
                audioSource.PlayOneShot(ActiveWeapon.reloadClip);

            Vector3 origMag = _magTransform != null ? _magTransform.localPosition : Vector3.zero;
            float elapsed = 0f;
            float dur = ActiveWeapon.reloadDuration;
            while (elapsed < dur)
            {
                elapsed += Time.deltaTime;
                float p = elapsed / dur;
                if (_magTransform != null)
                {
                    float drop = p < 0.45f ? (p / 0.45f) : (1f - (p - 0.45f) / 0.55f);
                    _magTransform.localPosition = origMag + Vector3.down * (drop * 0.22f);
                }
                yield return null;
            }
            if (_magTransform != null) _magTransform.localPosition = origMag;

            int needed = ActiveWeapon.magazineSize - CurrentMagAmmo;
            int taken = Mathf.Min(needed, CurrentReserveAmmo);
            CurrentMagAmmo += taken;
            CurrentReserveAmmo -= taken;
            IsReloading = false;
            OnAmmoChanged?.Invoke(CurrentMagAmmo, CurrentReserveAmmo, ActiveWeapon);
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            foreach (Transform c in parent)
            {
                if (c.name == targetName) return c;
                var found = FindDeepChild(c, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
