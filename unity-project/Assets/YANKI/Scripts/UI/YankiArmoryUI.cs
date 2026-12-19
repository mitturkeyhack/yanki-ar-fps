using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Yanki.Core;
using Yanki.AR;
using Yanki.Weapons;

namespace Yanki.UI
{
    /// <summary>
    /// YANKI 3 Ekranlı Ana Arayüz Kontrolcüsü:
    /// 1) 4v4 Takım Çatışması Lobisi (ODA 4826 · MAVİ TAKIM vs TURUNCU TAKIM)
    /// 2) Silah Seçimi (AR-7, AK-47M, V-9, K-12, SR-98, P-18 · Printstream / YANKI kaplama)
    /// 3) Canlı AR Savaş HUD (Skor, Süre, +100 Can, Mermi, Hitmarker, Kalibrasyon butonu).
    /// </summary>
    public class YankiArmoryUI : MonoBehaviour
    {
        [Header("Paneller")]
        public GameObject lobbyPanel;
        public GameObject armoryPanel;
        public GameObject combatHudPanel;

        [Header("Savaş HUD Bileşenleri")]
        public TMP_Text blueScoreText;
        public TMP_Text orangeScoreText;
        public TMP_Text timerText;
        public TMP_Text hpText;
        public Image hpFillBar;
        public TMP_Text ammoText;
        public TMP_Text weaponNameText;
        public GameObject hitMarkerObj;
        public Image damageVignette;

        [Header("Silahlık Barları")]
        public Image statDamageBar;
        public Image statFireRateBar;
        public Image statControlBar;

        [Header("Sistem Bağlantıları")]
        public FPSWeaponController weaponController;
        public TargetTrackerHUD targetTracker;

        private float _hitMarkerTimer;
        private float _damageFlashAlpha;

        private void OnEnable()
        {
            if (weaponController != null)
                weaponController.OnAmmoChanged += HandleAmmoChanged;
            if (targetTracker != null)
                targetTracker.OnHitConfirmed += HandleHitConfirmed;
            if (MatchManager.Instance != null)
            {
                MatchManager.Instance.OnScoresChanged += RefreshScoreboard;
                MatchManager.Instance.OnLocalDamaged += HandleLocalDamaged;
            }
        }

        private void OnDisable()
        {
            if (weaponController != null)
                weaponController.OnAmmoChanged -= HandleAmmoChanged;
            if (targetTracker != null)
                targetTracker.OnHitConfirmed -= HandleHitConfirmed;
            if (MatchManager.Instance != null)
            {
                MatchManager.Instance.OnScoresChanged -= RefreshScoreboard;
                MatchManager.Instance.OnLocalDamaged -= HandleLocalDamaged;
            }
        }

        public void ShowLobby()
        {
            if (lobbyPanel) lobbyPanel.SetActive(true);
            if (armoryPanel) armoryPanel.SetActive(false);
            if (combatHudPanel) combatHudPanel.SetActive(false);
        }

        public void ShowArmory()
        {
            if (lobbyPanel) lobbyPanel.SetActive(false);
            if (armoryPanel) armoryPanel.SetActive(true);
            if (combatHudPanel) combatHudPanel.SetActive(false);
        }

        public void StartCombatMode()
        {
            if (lobbyPanel) lobbyPanel.SetActive(false);
            if (armoryPanel) armoryPanel.SetActive(false);
            if (combatHudPanel) combatHudPanel.SetActive(true);
            ARCombatRig.Instance?.CalibrateSharedOrigin(false);
            MatchManager.Instance?.StartMatch();
            RefreshScoreboard();
        }

        public void SelectWeaponIndex(int idx)
        {
            weaponController?.EquipWeapon(idx);
        }

        private void HandleAmmoChanged(int mag, int reserve, WeaponConfig cfg)
        {
            if (ammoText) ammoText.text = $"{mag} / {reserve}";
            if (weaponNameText && cfg != null) weaponNameText.text = cfg.displayName;
            if (cfg != null)
            {
                if (statDamageBar) statDamageBar.fillAmount = cfg.statDamage / 100f;
                if (statFireRateBar) statFireRateBar.fillAmount = cfg.statFireRate / 100f;
                if (statControlBar) statControlBar.fillAmount = cfg.statControl / 100f;
            }
        }

        private void HandleHitConfirmed(bool headshot, float dmg, string victim)
        {
            _hitMarkerTimer = 0.22f;
            if (hitMarkerObj) hitMarkerObj.SetActive(true);
        }

        private void HandleLocalDamaged(float dmg, string attacker, bool headshot)
        {
            _damageFlashAlpha = 0.78f;
            RefreshScoreboard();
        }

        private void RefreshScoreboard()
        {
            var mm = MatchManager.Instance;
            if (mm == null) return;
            if (blueScoreText) blueScoreText.text = mm.BlueScore.ToString("00");
            if (orangeScoreText) orangeScoreText.text = mm.OrangeScore.ToString("00");
            if (hpText) hpText.text = Mathf.RoundToInt(mm.localHealth).ToString();
            if (hpFillBar) hpFillBar.fillAmount = Mathf.Clamp01(mm.localHealth / 100f);
        }

        private void Update()
        {
            if (MatchManager.Instance != null && timerText != null)
            {
                float t = MatchManager.Instance.RemainingTime;
                int mins = Mathf.FloorToInt(t / 60f);
                int secs = Mathf.FloorToInt(t % 60f);
                timerText.text = $"{mins:00}:{secs:00}";
            }

            if (_hitMarkerTimer > 0f)
            {
                _hitMarkerTimer -= Time.deltaTime;
                if (_hitMarkerTimer <= 0f && hitMarkerObj) hitMarkerObj.SetActive(false);
            }

            if (_damageFlashAlpha > 0f && damageVignette != null)
            {
                _damageFlashAlpha = Mathf.Max(0f, _damageFlashAlpha - Time.deltaTime * 2.4f);
                var c = damageVignette.color;
                c.a = _damageFlashAlpha;
                damageVignette.color = c;
            }
        }
    }
}
