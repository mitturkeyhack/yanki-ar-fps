package com.yanki.arfps

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Bundle
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.webkit.JavascriptInterface
import android.webkit.PermissionRequest
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.appcompat.app.AppCompatActivity
import androidx.core.app.ActivityCompat
import androidx.core.content.ContextCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.webkit.WebViewAssetLoader
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.util.concurrent.Executors

/**
 * YANKI AR FPS — Native Android Host Activity:
 * 1) Serves bundled Three.js + 8 real Blender PBR .glb weapons + armored FPS gloves from
 *    https://appassets.androidplatform.net/assets/index.html (true HTTPS origin for rear camera!)
 * 2) Auto-grants WebView rear-camera permission once Android CAMERA permission is approved
 * 3) Provides zero-server native Wi-Fi LAN UDP Broadcast bridge (port 47777) with MulticastLock
 *    so Android phones on the same Wi-Fi play 4v4 Team Match directly with <10ms latency
 * 4) Native Android haptic vibration for gunshots, headshots, and getting-hit feedback.
 */
class MainActivity : AppCompatActivity() {

    private lateinit var webView: WebView
    private var udpSocket: DatagramSocket? = null
    private var multicastLock: WifiManager.MulticastLock? = null
    @Volatile private var udpRunning = false
    private val ioExecutor = Executors.newSingleThreadExecutor()

    companion object {
        private const val REQ_CAMERA = 1001
        private const val UDP_PORT = 47777
        private const val APP_URL = "https://appassets.androidplatform.net/assets/index.html"
    }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableImmersiveFullscreen()

        webView = WebView(this)
        setContentView(webView)

        val assetLoader = WebViewAssetLoader.Builder()
            .addPathHandler("/assets/", WebViewAssetLoader.AssetsPathHandler(this))
            .build()

        webView.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            mediaPlaybackRequiresUserGesture = false
            allowFileAccess = false
            allowContentAccess = false
            cacheMode = WebSettings.LOAD_DEFAULT
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
        }

        webView.addJavascriptInterface(YankiNativeBridge(), "YankiNative")

        webView.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(
                view: WebView,
                request: WebResourceRequest
            ): WebResourceResponse? {
                return assetLoader.shouldInterceptRequest(request.url)
            }
        }

        webView.webChromeClient = object : WebChromeClient() {
            override fun onPermissionRequest(request: PermissionRequest) {
                runOnUiThread {
                    val grants = request.resources.filter {
                        it == PermissionRequest.RESOURCE_VIDEO_CAPTURE ||
                            it == PermissionRequest.RESOURCE_AUDIO_CAPTURE
                    }.toTypedArray()
                    if (grants.isNotEmpty()) request.grant(grants)
                    else request.deny()
                }
            }
        }

        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA)
            != PackageManager.PERMISSION_GRANTED
        ) {
            ActivityCompat.requestPermissions(this, arrayOf(Manifest.permission.CAMERA), REQ_CAMERA)
        } else {
            webView.loadUrl(APP_URL)
        }

        startWifiUdpArena()
    }

    override fun onRequestPermissionsResult(
        requestCode: Int,
        permissions: Array<out String>,
        grantResults: IntArray
    ) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == REQ_CAMERA) {
            webView.loadUrl(APP_URL)
        }
    }

    private fun enableImmersiveFullscreen() {
        WindowCompat.setDecorFitsSystemWindows(window, false)
        val controller = WindowInsetsControllerCompat(window, window.decorView)
        controller.hide(WindowInsetsCompat.Type.systemBars())
        controller.systemBarsBehavior =
            WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
    }

    private fun startWifiUdpArena() {
        try {
            val wm = applicationContext.getSystemService(Context.WIFI_SERVICE) as? WifiManager
            multicastLock = wm?.createMulticastLock("YankiAR_UDP")?.apply {
                setReferenceCounted(true)
                acquire()
            }
            val sock = DatagramSocket(null)
            sock.reuseAddress = true
            sock.broadcast = true
            sock.bind(InetSocketAddress(UDP_PORT))
            udpSocket = sock
            udpRunning = true

            Thread {
                val buf = ByteArray(4096)
                val packet = DatagramPacket(buf, buf.size)
                while (udpRunning && !sock.isClosed) {
                    try {
                        sock.receive(packet)
                        val msg = String(packet.data, 0, packet.length, Charsets.UTF_8)
                        val quoted = JSONObject.quote(msg)
                        runOnUiThread {
                            webView.evaluateJavascript(
                                "window.onYankiUdpPacket && window.onYankiUdpPacket($quoted);",
                                null
                            )
                        }
                    } catch (_: Exception) {
                        if (!udpRunning) break
                    }
                }
            }.apply { isDaemon = true }.start()
        } catch (_: Exception) {
            // Gracefully fall back to solo/offline training mode if Wi-Fi UDP unavailable
        }
    }

    override fun onDestroy() {
        udpRunning = false
        try { udpSocket?.close() } catch (_: Exception) {}
        try { if (multicastLock?.isHeld == true) multicastLock?.release() } catch (_: Exception) {}
        ioExecutor.shutdownNow()
        super.onDestroy()
    }

    private fun getDeviceLanIp(): String {
        try {
            val ifaces = NetworkInterface.getNetworkInterfaces()
            while (ifaces.hasMoreElements()) {
                val nif = ifaces.nextElement()
                if (!nif.isUp || nif.isLoopback) continue
                val addrs = nif.inetAddresses
                while (addrs.hasMoreElements()) {
                    val addr = addrs.nextElement()
                    if (addr is Inet4Address && !addr.isLoopbackAddress) {
                        return addr.hostAddress ?: "Wi-Fi"
                    }
                }
            }
        } catch (_: Exception) {}
        return "Yerel Mod"
    }

    private fun doVibrate(ms: Long) {
        try {
            val vib: Vibrator? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                (getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as? VibratorManager)?.defaultVibrator
            } else {
                @Suppress("DEPRECATION")
                getSystemService(Context.VIBRATOR_SERVICE) as? Vibrator
            }
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                vib?.vibrate(VibrationEffect.createOneShot(ms, VibrationEffect.DEFAULT_AMPLITUDE))
            } else {
                @Suppress("DEPRECATION")
                vib?.vibrate(ms)
            }
        } catch (_: Exception) {}
    }

    inner class YankiNativeBridge {
        @JavascriptInterface
        fun sendUdp(jsonPayload: String) {
            ioExecutor.execute {
                val sock = udpSocket ?: return@execute
                try {
                    val data = jsonPayload.toByteArray(Charsets.UTF_8)
                    val pkt = DatagramPacket(
                        data,
                        data.size,
                        InetAddress.getByName("255.255.255.255"),
                        UDP_PORT
                    )
                    sock.send(pkt)
                } catch (_: Exception) {}
            }
        }

        @JavascriptInterface
        fun vibrate(ms: Int) {
            doVibrate(ms.toLong().coerceIn(8L, 250L))
        }

        @JavascriptInterface
        fun getLocalIp(): String = getDeviceLanIp()

        @JavascriptInterface
        fun isNativeApp(): Boolean = true
    }
}
