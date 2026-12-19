#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Yanki.UI;

namespace Yanki.EditorTools
{
    /// <summary>
    /// Unity üst menüsünden tek tıkla (YANKI -> 2. Premium Menü & Kırmızı Hasar HUD Sahnesini Kur)
    /// AAA karanlık-cam estetiğinde 4v4 Lobi, 8'li Silah Seçimi, Savaş HUD ve
    /// Kırmızı Hasar Vinyeti + Yönlü Vuruş Oku Canvas hiyerarşisini otomatik oluşturur.
    /// </summary>
    public static class YankiPremiumUIBuilder
    {
        [MenuItem("YANKI/2. Premium Menü & Kırmızı Hasar HUD Sahnesini Kur")]
        public static void BuildPremiumUICanvas()
        {
            var canvasGo = new GameObject("YANKI_Premium_HUD_Canvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var armoryUI = canvasGo.AddComponent<YankiArmoryUI>();
            var damageFX = canvasGo.AddComponent<DamageFeedbackFX>();

            // 1) Tam Ekran Kırmızı Kan/Hasar Vinyeti (YankiDamageVignette.shader bağlı!)
            var bloodGo = CreateFullRect("Blood_Damage_Vignette", canvasGo.transform);
            var bloodImg = bloodGo.AddComponent<Image>();
            bloodImg.raycastTarget = false;
            var bloodShader = Shader.Find("YANKI/UI/DamageBloodVignette");
            if (bloodShader != null) bloodImg.material = new Material(bloodShader);
            else bloodImg.color = new Color(0.85f, 0.04f, 0.05f, 0f);
            damageFX.bloodVignetteImage = bloodImg;

            // 2) 360° Yönlü Kırmızı Vuruş Oku (Ekran Merkezinde)
            var arcRoot = new GameObject("Directional_Hit_Arc", typeof(RectTransform), typeof(CanvasGroup));
            arcRoot.transform.SetParent(canvasGo.transform, false);
            var arcRt = arcRoot.GetComponent<RectTransform>();
            arcRt.sizeDelta = new Vector2(360, 360);
            var arcCg = arcRoot.GetComponent<CanvasGroup>();
            arcCg.alpha = 0f;
            arcCg.blocksRaycasts = false;

            var arcTip = new GameObject("Red_Arc_Top", typeof(RectTransform), typeof(Image));
            arcTip.transform.SetParent(arcRoot.transform, false);
            var tipRt = arcTip.GetComponent<RectTransform>();
            tipRt.anchoredPosition = new Vector2(0, 155);
            tipRt.sizeDelta = new Vector2(120, 20);
            arcTip.GetComponent<Image>().color = new Color(1f, 0.12f, 0.14f, 0.92f);

            damageFX.directionalHitArc = arcRt;
            damageFX.directionalArcGroup = arcCg;

            // 3) VURULDUN (Downed) Kırmızı Katmanı
            var downedGo = CreateFullRect("Downed_Red_Overlay", canvasGo.transform);
            downedGo.AddComponent<Image>().color = new Color(0.32f, 0.01f, 0.02f, 0.72f);
            var downedTxt = CreateLabel("Downed_Text", downedGo.transform, "VURULDUN", 56, new Color(1f, 0.28f, 0.24f));
            downedGo.SetActive(false);
            damageFX.downedOverlayPanel = downedGo;
            damageFX.downedInfoText = downedTxt;

            // 4) 4v4 Lobi, Silahlık & Savaş HUD Panelleri
            var lobby = CreateFullRect("Panel_Lobby_4v4", canvasGo.transform);
            lobby.AddComponent<Image>().color = new Color(0.04f, 0.055f, 0.085f, 0.94f);
            CreateLabel("Lobby_Title", lobby.transform, "YANKI // TAKIM ÇATIŞMASI 4v4 · ODA 4826", 44, new Color(0.98f, 0.48f, 0.09f));

            var armory = CreateFullRect("Panel_Armory_8Weapons", canvasGo.transform);
            armory.AddComponent<Image>().color = new Color(0.04f, 0.05f, 0.075f, 0.88f);
            CreateLabel("Armory_Title", armory.transform, "SİLAH SEÇİMİ · AR-7 / AK-47M / SC-16 / V-9 / VX-45 / K-12 / SR-98 / P-18", 32, Color.white);
            armory.SetActive(false);

            var hud = CreateFullRect("Panel_Combat_HUD", canvasGo.transform);
            hud.SetActive(false);

            armoryUI.lobbyPanel = lobby;
            armoryUI.armoryPanel = armory;
            armoryUI.combatHudPanel = hud;

            Selection.activeGameObject = canvasGo;
            Debug.Log("[YANKI] Premium Mobil Arayüz & Kırmızı Hasar Vinyeti Canvas sahneye kuruldu!");
        }

        private static GameObject CreateFullRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return go;
        }

        private static TMP_Text CreateLabel(string name, Transform parent, string text, float size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(1400, 140);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = color;
            return tmp;
        }
    }
}
#endif
