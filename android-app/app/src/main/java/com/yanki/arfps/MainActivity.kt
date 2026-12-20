package com.yanki.arfps

import android.Manifest
import android.hardware.Sensor
import android.hardware.SensorManager
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.location.Location
import android.location.LocationListener
import android.location.LocationManager
import android.annotation.SuppressLint
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.net.NetworkInfo
import android.net.wifi.WifiManager
import android.net.wifi.WpsInfo
import android.net.wifi.p2p.WifiP2pConfig
import android.net.wifi.p2p.WifiP2pDevice
import android.net.wifi.p2p.WifiP2pInfo
import android.net.wifi.p2p.WifiP2pManager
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
import org.json.JSONArray
import org.json.JSONObject
import java.io.BufferedReader
import java.io.BufferedWriter
import java.io.InputStreamReader
import java.io.OutputStreamWriter
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.Executors

/**
 * YANKI AR FPS v1.1 — Native Android Host Activity:
 * 1) Real Rear Camera via WebViewAssetLoader HTTPS origin
 * 2) TRUE WI-FI DIRECT (WifiP2pManager): phones automatically discover & pair outdoors
 *    WITHOUT any Wi-Fi router or internet! Includes P2P Group Owner TCP Relay (port 47778)
 *    + automatic P2P Client socket connection + regular Wi-Fi UDP Broadcast (port 47777).
 * 3) Native haptic vibration for gunshots, headshots, and getting-hit feedback.
 */
class MainActivity : AppCompatActivity() {

    private lateinit var webView: WebView
    @Volatile private var webLoaded = false

    // Regular Wi-Fi LAN UDP Broadcast (works indoors when on same Wi-Fi)
    @Volatile private var udpSocket: DatagramSocket? = null
    private var multicastLock: WifiManager.MulticastLock? = null
    @Volatile private var running = false

    // True Wi-Fi Direct (WifiP2pManager — works outdoors with ZERO router!)
    private var p2pManager: WifiP2pManager? = null
    private var p2pChannel: WifiP2pManager.Channel? = null
    private var p2pReceiver: BroadcastReceiver? = null
    @Volatile private var p2pServerSocket: ServerSocket? = null
    @Volatile private var p2pClientSocket: Socket? = null
    @Volatile private var p2pClientWriter: BufferedWriter? = null
    @Volatile private var generation = 0
    private var groupEndpoint = ""
    private val serverClients = CopyOnWriteArrayList<Socket>()
    private val p2pServerWriters = CopyOnWriteArrayList<BufferedWriter>()
    @Volatile private var p2pConnected = false
    @Volatile private var p2pIsOwner = false
    @Volatile private var localPlay=false
    @Volatile private var autoConnectWanted = false
    @Volatile private var p2pStatusText = "Wi-Fi Direct Hazır"

    private val ioExecutor = Executors.newCachedThreadPool()

    companion object {
        private const val REQ_PERMS = 1001
        private const val UDP_PORT = 47777
        private const val P2P_TCP_PORT = 47778
        private const val APP_URL = "https://appassets.androidplatform.net/assets/index.html"
    }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableImmersiveFullscreen()

        webView = WebView(this)
        webView.setBackgroundColor(android.graphics.Color.TRANSPARENT)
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
                if(request.url.scheme=="https" && request.url.host=="appassets.androidplatform.net" && request.url.path=="/ar-input") {
                    val data=live?.takeFrame()?:ByteArray(0)
                    return WebResourceResponse("application/octet-stream",null,200,"OK",
                        mapOf("Cache-Control" to "no-store","Cross-Origin-Resource-Policy" to "same-origin"),data.inputStream())
                }
                val resp = assetLoader.shouldInterceptRequest(request.url) ?: return null
                val path = request.url.path?.lowercase() ?: ""
                val mime = when {
                    path.endsWith(".wasm") -> "application/wasm"
                    path.endsWith(".js") || path.endsWith(".mjs") -> "application/javascript"
                    path.endsWith(".tflite") || path.endsWith(".task") || path.endsWith(".glb") -> "application/octet-stream"
                    else -> resp.mimeType
                }
                val headers = HashMap<String, String>()
                resp.responseHeaders?.let { headers.putAll(it) }
                headers["Access-Control-Allow-Origin"] = "*"
                return WebResourceResponse(
                    mime,
                    resp.encoding ?: "UTF-8",
                    200,
                    "OK",
                    headers,
                    resp.data
                )
            }

            override fun onPageFinished(view: WebView?, url: String?) {
                webLoaded = true
                pushDirectStatus(p2pStatusText, p2pConnected)
            }
        }

        webView.webChromeClient = object : WebChromeClient() {
            override fun onPermissionRequest(request: PermissionRequest) {
                runOnUiThread {
                    val grants = request.resources.filter {
                        it == PermissionRequest.RESOURCE_VIDEO_CAPTURE ||
                            it == PermissionRequest.RESOURCE_AUDIO_CAPTURE
                    }.toTypedArray()
                    if (grants.isNotEmpty()) request.grant(grants) else request.deny()
                }
            }
        }

        val needed = buildRequiredPermissions()
        if (needed.isNotEmpty()) {
            ActivityCompat.requestPermissions(this, needed.toTypedArray(), REQ_PERMS)
        } else {
            bootAppAndNetworking()
        }
    }

    private fun buildRequiredPermissions(): List<String> {
        val list = mutableListOf<String>()
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            list.add(Manifest.permission.CAMERA)
        }
        if (!localPlay) return list
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.NEARBY_WIFI_DEVICES) != PackageManager.PERMISSION_GRANTED) {
                list.add(Manifest.permission.NEARBY_WIFI_DEVICES)
            }
        } else {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.ACCESS_FINE_LOCATION) != PackageManager.PERMISSION_GRANTED) {
                list.add(Manifest.permission.ACCESS_FINE_LOCATION)
            }
        }
        return list
    }

    override fun onRequestPermissionsResult(
        requestCode: Int,
        permissions: Array<out String>,
        grantResults: IntArray
    ) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if(requestCode==1002) {
            if(!fine()) { gpsWanted=false;updateHud("denied") }
            sensors()
            return
        }
        if (requestCode == REQ_PERMS) {
            if (!running) {
                bootAppAndNetworking()
            } else if (localPlay && hasP2pPermission()) {
                if (p2pManager == null) initWifiDirect() else discoverWifiDirectPeers(autoConnectWanted)
            }
        }
    }

    private fun bootAppAndNetworking() {
        running = true
        webView.loadUrl(APP_URL)

    }

    private fun enableImmersiveFullscreen() {
        WindowCompat.setDecorFitsSystemWindows(window, false)
        val controller = WindowInsetsControllerCompat(window, window.decorView)
        controller.hide(WindowInsetsCompat.Type.systemBars())
        controller.systemBarsBehavior =
            WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
    }

    // =========================================================================
    // TRUE ANDROID WI-FI DIRECT (WifiP2pManager — Auto-Discover & Pair!)
    // =========================================================================
    private fun hasP2pPermission(): Boolean {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            ContextCompat.checkSelfPermission(this, Manifest.permission.NEARBY_WIFI_DEVICES) == PackageManager.PERMISSION_GRANTED
        } else {
            ContextCompat.checkSelfPermission(this, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED
        }
    }

    @SuppressLint("MissingPermission")
    private fun initWifiDirect() {
        try {
            p2pManager = getSystemService(Context.WIFI_P2P_SERVICE) as? WifiP2pManager
            p2pChannel = p2pManager?.initialize(this, mainLooper, null)
            if (p2pManager == null || p2pChannel == null) return

            val filter = IntentFilter().apply {
                addAction(WifiP2pManager.WIFI_P2P_STATE_CHANGED_ACTION)
                addAction(WifiP2pManager.WIFI_P2P_PEERS_CHANGED_ACTION)
                addAction(WifiP2pManager.WIFI_P2P_CONNECTION_CHANGED_ACTION)
            }

            p2pReceiver = object : BroadcastReceiver() {
                override fun onReceive(context: Context, intent: Intent) {
                    when (intent.action) {
                        WifiP2pManager.WIFI_P2P_STATE_CHANGED_ACTION -> {
                            val st = intent.getIntExtra(WifiP2pManager.EXTRA_WIFI_STATE, -1)
                            if (st == WifiP2pManager.WIFI_P2P_STATE_ENABLED) {
                                pushDirectStatus("Wi-Fi Direct Aktif · Cihaz Aranıyor...", p2pConnected)
                                discoverWifiDirectPeers(false)
                            } else {
                                closeP2pSockets()
                                pushDirectStatus("Wi-Fi Kapalı (Wi-Fi açın)", false)
                            }
                        }

                        WifiP2pManager.WIFI_P2P_PEERS_CHANGED_ACTION -> {
                            if (!hasP2pPermission()) return
                            p2pManager?.requestPeers(p2pChannel) { peerList ->
                                val arr = JSONArray()
                                var firstAvailable: WifiP2pDevice? = null
                                for (dev in peerList.deviceList) {
                                    val obj = JSONObject().apply {
                                        put("name", dev.deviceName ?: "Android Telefon")
                                        put("address", dev.deviceAddress ?: "")
                                        put("status", dev.status)
                                    }
                                    arr.put(obj)
                                    if (firstAvailable == null && dev.status == WifiP2pDevice.AVAILABLE) {
                                        firstAvailable = dev
                                    }
                                }
                                pushPeersToWeb(arr.toString())

                                if (autoConnectWanted && !p2pConnected && firstAvailable != null) {
                                    autoConnectWanted = false
                                    connectToP2pPeer(firstAvailable.deviceAddress)
                                }
                            }
                        }

                        WifiP2pManager.WIFI_P2P_CONNECTION_CHANGED_ACTION -> {
                            @Suppress("DEPRECATION")
                            val netInfo = intent.getParcelableExtra<NetworkInfo>(WifiP2pManager.EXTRA_NETWORK_INFO)
                            if (netInfo?.isConnected == true) {
                                p2pManager?.requestConnectionInfo(p2pChannel) { info: WifiP2pInfo ->
                                    handleP2pConnectionInfo(info)
                                }
                            } else {
                                closeP2pSockets()
                                pushDirectStatus("Wi-Fi Direct Aranıyor...", false)
                            }
                        }
                    }
                }
            }
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                registerReceiver(p2pReceiver, filter, Context.RECEIVER_NOT_EXPORTED)
            } else {
                @Suppress("UnspecifiedRegisterReceiverFlag")
                registerReceiver(p2pReceiver, filter)
            }

            // Connection broadcasts are not sticky on Android 10+.
            checkExistingGroup()
            discoverWifiDirectPeers(false)
        } catch (_: Exception) {
            pushDirectStatus("Yerel Wi-Fi Modu", false)
        }
    }

    @SuppressLint("MissingPermission")
    private fun discoverWifiDirectPeers(autoPair: Boolean) {
        if (!localPlay) return
        if (!hasP2pPermission()) {
            pushDirectStatus("Yakın Cihaz izni isteniyor...", false)
            val perms = buildRequiredPermissions()
            if (perms.isNotEmpty()) {
                ActivityCompat.requestPermissions(this, perms.toTypedArray(), REQ_PERMS)
            }
            return
        }
        autoConnectWanted = autoPair
        p2pManager?.discoverPeers(p2pChannel, object : WifiP2pManager.ActionListener {
            override fun onSuccess() {
                pushDirectStatus(
                    if (autoPair) "Otomatik Eşleşme Aranıyor..." else "Yakındaki Telefonlar Taranıyor...",
                    p2pConnected
                )
            }
            override fun onFailure(reason: Int) {
                pushDirectStatus("Wi-Fi Direct Tarama Beklemede ($reason)", p2pConnected)
            }
        })
    }

    @SuppressLint("MissingPermission")
    private fun connectToP2pPeer(deviceAddress: String) {
        if (!hasP2pPermission() || deviceAddress.isBlank()) return
        val cfg = WifiP2pConfig().apply {
            this.deviceAddress = deviceAddress
            wps.setup = WpsInfo.PBC
        }
        pushDirectStatus("Wi-Fi Direct Bağlanıyor...", false)
        p2pManager?.connect(p2pChannel, cfg, object : WifiP2pManager.ActionListener {
            override fun onSuccess() {
                pushDirectStatus("Eşleşme İsteği Gönderildi...", false)
            }
            override fun onFailure(reason: Int) {
                pushDirectStatus("Bağlantı Başarısız ($reason) · Tekrar dene", false)
            }
        })
    }

    private var foreground=false
    private var playing=false
    private var gpsWanted=false
    private var listening=false
    private var gpsRunning=false
    private var origin: Location?=null
    private var lastPulse=0L
    private var accelerations=0
    private var rotations=0
    private var gyroPresent=false
    private val motion by lazy {getSystemService(Context.SENSOR_SERVICE) as SensorManager}
    private val gps by lazy {getSystemService(Context.LOCATION_SERVICE) as LocationManager}
    private fun updateHud(signal:String, speed:Int=0, metres:Int=-1) {
        if (running && foreground && webLoaded)
            webView.evaluateJavascript("window.yankiSignal && window.yankiSignal('$signal',$speed,$metres)", null)
    }
    private val movement=object: SensorEventListener {
        override fun onAccuracyChanged(sensor:Sensor?, accuracy:Int) {}
        override fun onSensorChanged(e:SensorEvent) {
            if (!playing || !foreground || !listening) return
            val v=e.values
            val norm=kotlin.math.sqrt(v[0]*v[0]+v[1]*v[1]+v[2]*v[2])
            val fast=when(e.sensor.type) {
                Sensor.TYPE_GYROSCOPE -> {
                    rotations=if(norm>1.55f) rotations+1 else 0
                    rotations>=2
                }
                Sensor.TYPE_ACCELEROMETER -> {
                    val delta=kotlin.math.abs(norm-SensorManager.GRAVITY_EARTH)
                    accelerations=if(delta>4.8f) accelerations+1 else 0
                    accelerations>=2
                }
                else -> false
            }
            if(fast && e.timestamp-lastPulse>=105000000L) {
                lastPulse=e.timestamp
                updateHud("motion")
            }
        }
    }
    private val positions=object:LocationListener {
        override fun onLocationChanged(fix:Location){
            if (!foreground || !gpsWanted || !gpsRunning) return
            val age=android.os.SystemClock.elapsedRealtimeNanos()-fix.elapsedRealtimeNanos
            if (age !in 0L..5000000000L || !fix.hasAccuracy() || fix.accuracy !in 0.01f..12f) {
                updateHud("weak")
                return
            }
            if(origin==null) origin=Location(fix)
            val start=origin ?: return
            val distance=fix.distanceTo(start)
            val metres=if(distance<=fix.accuracy+start.accuracy) -1 else (distance/5f).toInt()*5
            val usable=fix.hasSpeed() && fix.speed in 0f..25f &&
                (Build.VERSION.SDK_INT<26 || (fix.hasSpeedAccuracy() && fix.speedAccuracyMetersPerSecond<=1.2f))
            updateHud("fix",if(usable) (fix.speed*10).toInt() else 0,metres)
        }
        override fun onProviderDisabled(provider:String){ updateHud("off") }
        override fun onProviderEnabled(provider:String){ updateHud("seeking") }
        @Deprecated("Legacy callback")
        override fun onStatusChanged(provider:String?, status:Int, extras:Bundle?){}
    }
    private fun fine()=ContextCompat.checkSelfPermission(this,Manifest.permission.ACCESS_FINE_LOCATION)==PackageManager.PERMISSION_GRANTED
    @SuppressLint("MissingPermission")
    private fun sensors() {
        if (foreground && playing && !listening) {
            accelerations=0; rotations=0; lastPulse=0
            val a=motion.getDefaultSensor(Sensor.TYPE_ACCELEROMETER)
            val g=motion.getDefaultSensor(Sensor.TYPE_GYROSCOPE)
            val hasA=a!=null && motion.registerListener(movement,a,40000)
            gyroPresent=g!=null && motion.registerListener(movement,g,40000)
            listening=hasA || gyroPresent
            updateHud(if(hasA && gyroPresent) "both" else if(listening) "single" else "none")
        } else if ((!foreground || !playing) && listening) {
            listening=false
            motion.unregisterListener(movement)
        }
        if (!gpsWanted || !foreground || !fine()) {
            if(gpsRunning) {
                gpsRunning=false
                try {gps.removeUpdates(positions)} catch(_:Exception){}
            }
            if(!gpsWanted) origin=null
            if(gpsWanted && foreground && !fine()) updateHud("denied")
            return
        }
        if(gpsRunning) return
        try {
            gps.requestLocationUpdates(LocationManager.GPS_PROVIDER,1500L,0f,positions,android.os.Looper.getMainLooper())
            gpsRunning=true
            updateHud(if(gps.isProviderEnabled(LocationManager.GPS_PROVIDER)) "seeking" else "off")
        } catch(_:Exception) {
            updateHud("unavailable")
        }
    }

    override fun onResume() {
        super.onResume()
        foreground=true
        sensors()
        if (running && localPlay) checkExistingGroup()
    }

    @SuppressLint("MissingPermission")
    private fun checkExistingGroup() {
        val channel = p2pChannel ?: return
        if (!hasP2pPermission()) return
        try {
            p2pManager?.requestConnectionInfo(channel) { info ->
                if (!running) return@requestConnectionInfo
                if (info.groupFormed) handleP2pConnectionInfo(info)
                else if (p2pConnected) closeP2pSockets()
            }
        } catch (_: SecurityException) {
            pushDirectStatus("Yakın cihaz iznini kontrol et", false)
        }
    }

    private fun handleP2pConnectionInfo(info: WifiP2pInfo) {
        if (!localPlay || !info.groupFormed || info.groupOwnerAddress == null) return
        val ownerIp = info.groupOwnerAddress.hostAddress ?: return
        val endpoint = "${info.isGroupOwner}:$ownerIp"
        if (!running || (p2pConnected && groupEndpoint == endpoint)) return
        closeP2pSockets()
        groupEndpoint = endpoint
        p2pIsOwner = info.isGroupOwner
        p2pConnected = true
        val epoch = generation
        pushDirectStatus("Wi-Fi Direct grubu bağlı · Oda bekleniyor", true)
        ioExecutor.execute {
            var backoff = 400L
            while (current(epoch)) {
                try {
                    if (info.isGroupOwner) serveGroup(epoch) else joinGroup(epoch, ownerIp)
                    backoff = 400L
                } catch (_: Exception) {
                    if (!current(epoch)) break
                    pushDirectStatus("Wi-Fi Direct veri bağlantısı yenileniyor", false)
                }
                if (!current(epoch)) break
                try { Thread.sleep(backoff) } catch (_: InterruptedException) { break }
                backoff = (backoff * 2).coerceAtMost(4000L)
            }
        }
    }

    private fun current(epoch: Int) = running && p2pConnected && epoch == generation

    private fun serveGroup(epoch: Int) {
        ServerSocket().use { server ->
            server.reuseAddress = true
            synchronized(this) {
                if (!current(epoch)) return
                p2pServerSocket = server
            }
            server.bind(InetSocketAddress(P2P_TCP_PORT))
            while (current(epoch)) {
                val client = server.accept()
                synchronized(this) {
                    if (!current(epoch)) { client.close(); return }
                    serverClients.add(client)
                }
                ioExecutor.execute {
                    try {
                        client.tcpNoDelay = true
                        handleP2pServerClient(client,epoch)
                    } finally {
                        serverClients.remove(client)
                        try { client.close() } catch (_: Exception) {}
                    }
                }
            }
        }
    }

    private fun handleP2pServerClient(sock: Socket, epoch: Int) {
        val writer = BufferedWriter(OutputStreamWriter(sock.getOutputStream(), Charsets.UTF_8))
        val reader = BufferedReader(InputStreamReader(sock.getInputStream(), Charsets.UTF_8))
        synchronized(this) {
            if (!current(epoch)) return
            p2pServerWriters.add(writer)
        }
        pushDirectStatus("Wi-Fi Direct · Veri kanalı açık", true)
        try {
            while (current(epoch) && !sock.isClosed) {
                val line = reader.readLine() ?: break
                deliverPacketToWeb(line)
                // Relay to all other Wi-Fi Direct phones in the group!
                for (w in p2pServerWriters) {
                    if (w !== writer) {
                        try { synchronized(w) { w.write(line); w.newLine(); w.flush() } } catch (_: Exception) {}
                    }
                }
            }
        } catch (_: Exception) {
        } finally {
            p2pServerWriters.remove(writer)
            try { sock.close() } catch (_: Exception) {}
        }
    }

    private fun joinGroup(epoch: Int, hostIp: String) {
        Socket().use { sock ->
            sock.tcpNoDelay = true
            synchronized(this) {
                if (!current(epoch)) return
                p2pClientSocket = sock
            }
            try {
                sock.connect(InetSocketAddress(hostIp, P2P_TCP_PORT), 2500)
                val writer = BufferedWriter(OutputStreamWriter(sock.getOutputStream(), Charsets.UTF_8))
                val reader = BufferedReader(InputStreamReader(sock.getInputStream(), Charsets.UTF_8))
                synchronized(this) {
                    if (!current(epoch)) return
                    p2pClientWriter = writer
                }
                pushDirectStatus("Wi-Fi Direct · Veri kanalı açık", true)
                // No owner heartbeat means a broken channel, even without TCP EOF.
                sock.soTimeout = 9000
                while (current(epoch)) {
                    val line = reader.readLine() ?: break
                    if (current(epoch)) deliverPacketToWeb(line)
                }
            } finally {
                synchronized(this) {
                    if (p2pClientSocket === sock) {
                        p2pClientWriter = null
                        p2pClientSocket = null
                    }
                }
            }
        }
    }

    @Synchronized
    private fun closeP2pSockets() {
        generation++
        groupEndpoint = ""
        p2pConnected = false
        for (client in serverClients) try { client.close() } catch (_: Exception) {}
        serverClients.clear()
        p2pServerWriters.clear()
        try { p2pClientSocket?.close() } catch (_: Exception) {}
        try { p2pServerSocket?.close() } catch (_: Exception) {}
        p2pClientSocket = null
        p2pClientWriter = null
        p2pServerSocket = null
    }

    // =========================================================================
    // REGULAR WI-FI LAN UDP BROADCAST (Simultaneous Indoor Backup!)
    // =========================================================================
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

            ioExecutor.execute {
                val buf = ByteArray(12288)
                val packet = DatagramPacket(buf, buf.size)
                while (running && !sock.isClosed) {
                    try {
                        packet.length = buf.size
                        sock.receive(packet)
                        val msg = String(packet.data, 0, packet.length, Charsets.UTF_8)
                        deliverPacketToWeb(msg)
                    } catch (_: Exception) {
                        if (!running) break
                    }
                }
            }
        } catch (_: Exception) {}
    }

    private fun deliverPacketToWeb(msg: String) {
        if (!localPlay || !webLoaded) return
        val quoted = JSONObject.quote(msg)
        runOnUiThread {
            webView.evaluateJavascript("window.onYankiUdpPacket && window.onYankiUdpPacket($quoted);", null)
        }
    }

    private fun pushDirectStatus(status: String, connected: Boolean) {
        p2pStatusText = status
        if (!webLoaded) return
        val q = JSONObject.quote(status)
        runOnUiThread {
            webView.evaluateJavascript("window.onYankiDirectStatus && window.onYankiDirectStatus($q, $connected);", null)
        }
    }

    private fun pushPeersToWeb(jsonArrayStr: String) {
        if (!webLoaded) return
        val q = JSONObject.quote(jsonArrayStr)
        runOnUiThread {
            webView.evaluateJavascript("window.onYankiDirectPeers && window.onYankiDirectPeers($q);", null)
        }
    }

    override fun onDestroy() {
        foreground=false
        gpsWanted=false
        sensors()
        running = false
        try { p2pReceiver?.let { unregisterReceiver(it) } } catch (_: Exception) {}
        closeP2pSockets()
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
                        return addr.hostAddress ?: "Wi-Fi Direct"
                    }
                }
            }
        } catch (_: Exception) {}
        return "Wi-Fi Direct"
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

    @Volatile private var live:LiveArena?=null
    private fun stopArena(){
        val old=live
        live=null
        old?.stop()
    }
    private var scan: RoomScan? = null
    private fun stopScan() {
        scan?.stop()
        scan = null
    }
    override fun onPause() {
        if(live!=null){
            stopArena()
            webView.evaluateJavascript("window.arPaused && window.arPaused()",null)
        }
        stopScan()
        foreground=false
        sensors()
        super.onPause()
    }

    inner class YankiNativeBridge {
        @JavascriptInterface
        fun arena(command:Int,token:Int){
            runOnUiThread {
                when(command){
                    0->stopArena()
                    1->{
                        stopArena();stopScan()
                        if(!running||!foreground||!playing)return@runOnUiThread
                        lateinit var next:LiveArena
                        next=LiveArena(this@MainActivity,webView.parent as android.view.ViewGroup){data->
                            if(live===next) webView.evaluateJavascript("window.arSignal && window.arSignal($token,"+JSONObject.quote(data)+")",null)
                        }
                        live=next
                        next.start()
                    }
                    2->live?.command(1)
                    3->live?.command(2)
                }
            }
        }

        @JavascriptInterface
        fun setPlaying(value:Boolean) {
            runOnUiThread { playing=value; sensors() }
        }
        @JavascriptInterface
        fun setGps(enabled:Boolean) {
            runOnUiThread {
                gpsWanted=enabled
                if(enabled && !fine()) {
                    ActivityCompat.requestPermissions(this@MainActivity,arrayOf(Manifest.permission.ACCESS_FINE_LOCATION,Manifest.permission.ACCESS_COARSE_LOCATION),1002)
                } else sensors()
            }
        }

        @JavascriptInterface
        fun copyInvite(text: String) {
            if (!Regex("[A-Z2-9-]{23}").matches(text)) return
            runOnUiThread {
                val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as android.content.ClipboardManager
                clipboard.setPrimaryClip(android.content.ClipData.newPlainText("YANKI", text))
            }
        }
        @JavascriptInterface
        fun setLocalPlay(enabled: Boolean) {
            runOnUiThread {
                localPlay=enabled
                if (enabled) {
                    if (udpSocket==null) startWifiUdpArena()
                    if (p2pManager==null) initWifiDirect() else discoverWifiDirectPeers(false)
                    checkExistingGroup()
                } else {
                    autoConnectWanted=false
                    try { p2pReceiver?.let { unregisterReceiver(it) } } catch (_: Exception) {}
                    p2pReceiver=null
                    closeP2pSockets()
                    if(Build.VERSION.SDK_INT>=27) try {p2pChannel?.close()} catch(_:Exception){}
                    p2pManager=null
                    p2pChannel=null
                    try { udpSocket?.close() } catch (_: Exception) {}
                    udpSocket=null
                    try { if (multicastLock?.isHeld==true) multicastLock?.release() } catch (_: Exception) {}
                }
            }
        }

        @JavascriptInterface
        fun roomScan(enable: Boolean) {
            runOnUiThread {
                stopScan()
                if (enable && running && !isFinishing) {
                    val reader = RoomScan(this@MainActivity) { grid, status ->
                        val args = JSONObject.quote(grid) + "," + JSONObject.quote(status)
                        webView.evaluateJavascript("window.onRoomScan && window.onRoomScan($args)", null)
                    }
                    scan = reader
                    reader.start()
                }
            }
        }

        @JavascriptInterface
        fun sendUdp(jsonPayload: String) {
            if (!localPlay) return
            val clean = jsonPayload.replace("\n", " ")
            ioExecutor.execute {
                // 1) Send over Wi-Fi Direct TCP Relay (100% reliable without router!)
                if (p2pConnected) {
                    if (p2pIsOwner) {
                        for (w in p2pServerWriters) {
                            try { synchronized(w) { w.write(clean); w.newLine(); w.flush() } } catch (_: Exception) {}
                        }
                    } else {
                        p2pClientWriter?.let { w ->
                            try { synchronized(w) { w.write(clean); w.newLine(); w.flush() } } catch (_: Exception) {}
                        }
                    }
                }
                // 2) Also broadcast over standard Wi-Fi LAN UDP (works indoors on same modem!)
                val sock = udpSocket ?: return@execute
                try {
                    val data = clean.toByteArray(Charsets.UTF_8)
                    val pkt = DatagramPacket(data, data.size, InetAddress.getByName("255.255.255.255"), UDP_PORT)
                    sock.send(pkt)
                } catch (_: Exception) {}
            }
        }

        @JavascriptInterface
        fun startWifiDirectScan(autoPair: Boolean) {
            runOnUiThread { checkExistingGroup(); discoverWifiDirectPeers(autoPair) }
        }

        @JavascriptInterface
        fun connectWifiDirectPeer(macAddress: String) {
            runOnUiThread { connectToP2pPeer(macAddress) }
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
