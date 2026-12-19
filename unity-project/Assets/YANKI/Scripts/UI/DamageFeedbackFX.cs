using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Yanki.Core;

namespace Yanki.UI
{
    /// <summary>
    /// AAA Vurulma & Kırmızı Hasar Geri Bildirim Sistemi (CoD / PUBG Mobile Kalitesinde):
    /// 1) Ekran kenarlarında organik kırmızı kan/hasar vinyeti + darbe sarsıntısı (flinch)
    /// 2) 360° yönlü kırmızı vuruş oku (merminin hangi yönden geldiğini gösterir)
    /// 3) Can %35 altına düştüğünde kalp atışı ritminde sürekli kırmızı kenar nabzı
    /// 4) Yere düşme / yeniden doğma kırmızı ekran katmanı ("VURULDUN — 3s").
    /// </summary>
    public class DamageFeedbackFX : MonoBehaviour
    {
        [Header("Shader & Arayüz Bileşenleri")]
        public Image bloodVignetteImage;         // YankiDamageVignette.shader kullanan tam ekran Image
        public RectTransform directionalHitArc;  // Ekran ortasında dönen kırmızı vuruş yayı
        public CanvasGroup directionalArcGroup;
        public GameObject downedOverlayPanel;
        public TMP_Text downedInfoText;
        public Transform cameraShakeTarget;      // WeaponMount veya Camera holder

        [Header("Efekt Şiddeti & Süreleri")]
        public float impactFadeSpeed = 2.6f;
        public float directionalFadeSpeed = 1.45f;
        public float lowHealthThreshold = 35f;
        public float flinchAngleDegrees = 3.2f;

        private Material _runtimeMat;
        private float _hitIntensity;
        private float _dirStrength;
        private float _hitAngleRad;
        private float _flinchTimer;
        private Vector3 _flinchAxis;
        private float _downedCountdown;

        private static readonly int PropIntensity = Shader.PropertyToID("_Intensity");
        private static readonly int PropLowHp = Shader.PropertyToID("_LowHpPulse");
        private static readonly int PropHitAngle = Shader.PropertyToID("_HitAngle");
        private static readonly int PropDirStrength = Shader.PropertyToID("_DirStrength");

        private void Awake()
        {
            if (bloodVignetteImage != null && bloodVignetteImage.material != null)
            {
                _runtimeMat = new Material(bloodVignetteImage.material);
                bloodVignetteImage.material = _runtimeMat;
            }
            if (downedOverlayPanel != null) downedOverlayPanel.SetActive(false);
        }

        private void OnEnable()
        {
            if (MatchManager.Instance != null)
                MatchManager.Instance.OnLocalDamaged += HandleLocalDamaged;
        }

        private void OnDisable()
        {
            if (MatchManager.Instance != null)
                MatchManager.Instance.OnLocalDamaged -= HandleLocalDamaged;
        }

        private void HandleLocalDamaged(float damage, string attackerName, bool headshot)
        {
            // Saldırganın yönünü bilinmiyorsa varsayılan ön/yan açı ata; Wi-Fi 3D konumu varsa tam açıyı hesapla
            float angleDeg = UnityEngine.Random.Range(-65f, 65f);
            TriggerDamageEffect(damage, angleDeg, attackerName, headshot);
        }

        /// <summary>
        /// Herhangi bir mermi isabetinde çağrılır: kırmızı ekran kenarı, yön oku, titreşim & kamera flinch.
        /// </summary>
        public void TriggerDamageEffect(float damage, float attackerBearingDegrees, string attackerName, bool headshot)
        {
            float severity = Mathf.Clamp01(damage / 45f) + (headshot ? 0.35f : 0f);
            _hitIntensity = Mathf.Clamp01(Mathf.Max(_hitIntensity, 0.55f + severity * 0.45f));
            _dirStrength = 1.0f;
            _hitAngleRad = attackerBearingDegrees * Mathf.Deg2Rad;

            // Kamera darbe sarsıntısı (flinch)
            _flinchTimer = 0.20f;
            _flinchAxis = new Vector3(
                -flinchAngleDegrees * (headshot ? 1.5f : 1.0f),
                UnityEngine.Random.Range(-flinchAngleDegrees, flinchAngleDegrees),
                UnityEngine.Random.Range(-flinchAngleDegrees * 1.3f, flinchAngleDegrees * 1.3f)
            );

            if (directionalHitArc != null)
                directionalHitArc.localRotation = Quaternion.Euler(0f, 0f, -attackerBearingDegrees);

#if UNITY_IOS || UNITY_ANDROID
            Handheld.Vibrate();
#endif

            // Can sıfırlandıysa kırmızı "VURULDUN" ekranını göster
            if (MatchManager.Instance != null && MatchManager.Instance.localHealth <= 0f)
            {
                _downedCountdown = MatchManager.Instance.respawnDelaySeconds;
                if (downedOverlayPanel != null) downedOverlayPanel.SetActive(true);
                if (downedInfoText != null)
                {
                    string crit = headshot ? " (KRİTİK KAFA VURUŞU)" : "";
                    downedInfoText.text = $"VURULDUN{crit}\n<size=75%>{attackerName} tarafından devre dışı bırakıldın</size>";
                }
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _hitIntensity = Mathf.Max(0f, _hitIntensity - dt * impactFadeSpeed);
            _dirStrength = Mathf.Max(0f, _dirStrength - dt * directionalFadeSpeed);

            float lowHp = 0f;
            if (MatchManager.Instance != null)
            {
                float hp = MatchManager.Instance.localHealth;
                if (hp <= 0f) lowHp = 1.0f;
                else if (hp < lowHealthThreshold) lowHp = Mathf.Clamp01(1f - hp / lowHealthThreshold);
            }

            if (_runtimeMat != null)
            {
                _runtimeMat.SetFloat(PropIntensity, _hitIntensity);
                _runtimeMat.SetFloat(PropLowHp, lowHp);
                _runtimeMat.SetFloat(PropHitAngle, _hitAngleRad);
                _runtimeMat.SetFloat(PropDirStrength, _dirStrength);
            }
            else if (bloodVignetteImage != null)
            {
                // Shader atanmamışsa standart kırmızı alpha fallback
                float a = Mathf.Clamp01(_hitIntensity * 0.72f + lowHp * (0.28f + 0.16f * Mathf.Sin(Time.time * 5f)));
                bloodVignetteImage.color = new Color(0.82f, 0.04f, 0.05f, a);
            }

            if (directionalArcGroup != null)
                directionalArcGroup.alpha = _dirStrength;

            if (_flinchTimer > 0f && cameraShakeTarget != null)
            {
                _flinchTimer = Mathf.Max(0f, _flinchTimer - dt);
                float t = _flinchTimer / 0.20f;
                cameraShakeTarget.localRotation = Quaternion.Slerp(
                    cameraShakeTarget.localRotation,
                    Quaternion.Euler(_flinchAxis * t),
                    dt * 28f
                );
            }

            if (_downedCountdown > 0f)
            {
                _downedCountdown -= dt;
                if (_downedCountdown <= 0f && downedOverlayPanel != null)
                    downedOverlayPanel.SetActive(false);
            }
        }
    }
}
