# YANKI AR FPS — Gerçek Arka Kamera 4v4 Mobil Taktik FPS

**YANKI**, gerçek telefon arka kamerası üzerinde çalışan, **8 PUBG-sınıfı 3D PBR `.glb` silah modeli**, **karbon-fiber zırhlı 1. şahıs eldivenler**, **Printstream / YANKI / Obsidian Altın kaplamalar**, **ArUco 4×4 yaka kodu tanıma**, **sunucusuz yerel Wi-Fi UDP 4v4 takım modu** ve **gerçekçi kırmızı kan/hasar vinyeti + 360° yönlü vuruş oku** içeren eksiksiz bir mobil AR FPS projesidir.

---

## Android APK Kurulumu (Tek Tıkla İndir)

1. Sağdaki **[Releases](../../releases/latest)** bölümünden **`YANKI-AR-FPS.apk`** dosyasını telefonuna indir ve kur.
2. İlk açılışta **Kamera** iznini onayla.
3. **Kullanıcı adını**, **Oda Kodunu (`4826`)**, **Takımını (Mavi / Turuncu)** ve **ArUco Yaka Kodunu** seç.
4. **Silah Seçimi** ekranından 8 silahtan istediğini + kaplamayı (**Printstream / YANKI / Altın**) seçip **`▶ ARKA KAMERAYLA SAVAŞA BAŞLA`** butonuna bas!

### Aynı Wi-Fi'de 4v4 Takım Oyunu
- İki veya daha fazla telefonun aynı Wi-Fi ağına bağlı olması yeterlidir (**bilgisayar veya internet sunucusu gerekmez!**).
- Native Android Kotlin `DatagramSocket` (Port `47777` UDP Broadcast) telefonları otomatik eşleştirir.
- `printable-aruco-tags/yanki_aruco_collar_tags.png` dosyasını A4'e basıp **8×8 cm** keserek yakaya taktığınızda arka kamera rakibi milisaniyede kilitleyip (`◉ [T01] · 6m`) vuruş anında rakibin telefonunda **kırmızı hasar vinyeti + yönlü vuruş oku + titreşim** tetikler!

---

## 8'li PUBG-Sınıfı Modüler 3D Cephanelik

| Kod | Referans | Sınıf | 3D Model |
| :--- | :--- | :--- | :--- |
| **AR-7** | M416 | Taarruz | `ar7_yanki.glb` |
| **AK-47M** | AKM | 7.62 Ağır Taarruz | `akm_yanki.glb` |
| **SC-16** | SCAR-L | Modüler Taarruz | `scar_yanki.glb` |
| **V-9** | UMP45 | Susturuculu SMG | `v9_yanki.glb` |
| **VX-45** | KRISS Vector | Ultra Hızlı SMG | `vx45_yanki.glb` |
| **K-12** | S12K | Taktik Pompalı | `k12_yanki.glb` |
| **SR-98** | Kar98k | 8× Keskin Nişancı | `sr98_yanki.glb` |
| **P-18** | Glock-18 | Otomatik Tabanca | `p18_yanki.glb` |

---

## Klasör Yapısı

- `android-app/` — Native Kotlin Android projesi (Gradle 8.7 + `WebViewAssetLoader` + yerel Wi-Fi UDP köprüsü + 9 adet mobil PBR `.glb` modeli).
- `unity-project/` — Tam **Unity 6 (AR Foundation + ARKit/ARCore + Unity Sentis YOLOv8/MediaPipe + Saf C# ArUco + URP Printstream & Kırmızı Hasar Shader)** projesi.
- `printable-aruco-tags/` — Yazdırılabilir A4 ArUco 4×4 yaka kodları ve 8'li cephanelik Blender Cycles stüdyo vitrini.
