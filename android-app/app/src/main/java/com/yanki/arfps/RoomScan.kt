package com.yanki.arfps

import android.app.Activity
import android.opengl.GLES11Ext
import android.opengl.GLES20
import android.opengl.GLSurfaceView
import android.view.ViewGroup
import com.google.ar.core.*
import com.google.ar.core.exceptions.NotYetAvailableException
import java.nio.ByteOrder
import javax.microedition.khronos.egl.EGLConfig
import javax.microedition.khronos.opengles.GL10
import kotlin.math.*

// Lobby only. Each player starts from the same spot, looking in the same direction.
// The map is an approximate plan view, never a collision or player-identity oracle.
class RoomScan(private val activity: Activity, val report: (String,String)->Unit) : GLSurfaceView.Renderer {
    private var session: Session? = null
    private var surface: GLSurfaceView? = null
    private var origin: Pose? = null
    private var lastStamp = -1L
    private var lastRead = 0L
    private val counts = IntArray(576)
    @Volatile private var running = false

    fun start() {
        try {
            val s = Session(activity)
            session = s
            if (!s.isDepthModeSupported(Config.DepthMode.RAW_DEPTH_ONLY)) {
                report("", "Bu cihazda ham derinlik desteklenmiyor.")
                stop()
                return
            }
            s.configure(Config(s).apply {
                depthMode = Config.DepthMode.RAW_DEPTH_ONLY
                planeFindingMode = Config.PlaneFindingMode.DISABLED
                lightEstimationMode = Config.LightEstimationMode.DISABLED
            })
            s.resume()
            val gl = GLSurfaceView(activity)
            surface = gl
            running = true
            gl.setEGLContextClientVersion(2)
            gl.setRenderer(this)
            activity.addContentView(gl, ViewGroup.LayoutParams(2,2))
            gl.onResume()
            report("", "Başladığın yerden ayrılmadan telefonu yavaşça sağa sola kaydır.")
        } catch (_: Exception) {
            stop()
            report("", "AR taraması açılamadı. Kamera iznini ve Google Play AR Hizmetleri’ni kontrol et.")
        }
    }

    fun stop() {
        running=false
        surface?.let { gl ->
            gl.onPause()
            (gl.parent as? ViewGroup)?.removeView(gl)
        }
        surface=null
        val old=session
        session=null
        try { old?.pause() } catch (_: Exception) {}
        old?.close()
    }

    override fun onSurfaceCreated(gl: GL10?, config: EGLConfig?) {
        val texture=IntArray(1)
        GLES20.glGenTextures(1,texture,0)
        GLES20.glBindTexture(GLES11Ext.GL_TEXTURE_EXTERNAL_OES,texture[0])
        session?.setCameraTextureName(texture[0])
    }
    override fun onSurfaceChanged(gl: GL10?, width: Int, height: Int) {}
    override fun onDrawFrame(gl: GL10?) {
        if (!running) return
        try {
            val frame=session?.update() ?: return
            val camera=frame.camera
            if (camera.trackingState!=TrackingState.TRACKING || frame.timestamp-lastRead<140000000L) return
            lastRead=frame.timestamp
            if (origin==null) {
                val z=camera.pose.getZAxis()
                val yaw=atan2(z[0],z[2])
                origin=Pose(camera.pose.translation,floatArrayOf(0f,sin(yaw/2f),0f,cos(yaw/2f))).inverse()
            }
            val transform=origin!!.compose(camera.pose)
            val intr=camera.textureIntrinsics
            val f=intr.focalLength
            val c=intr.principalPoint
            val dims=intr.imageDimensions
            frame.acquireRawDepthImage16Bits().use { depth ->
                if (depth.timestamp==lastStamp) return
                lastStamp=depth.timestamp
                frame.acquireRawDepthConfidenceImage().use { confidence ->
                    val d=depth.planes[0]
                    val q=confidence.planes[0]
                    val data=d.buffer.order(ByteOrder.LITTLE_ENDIAN)
                    val certainty=q.buffer
                    val sample=FloatArray(3)
                    val out=FloatArray(3)
                    val seen=BooleanArray(576)
                    for (y in 0 until depth.height step 3) for (x in 0 until depth.width step 3) {
                        if ((certainty.get(y*q.rowStride+x*q.pixelStride).toInt() and 255)<145) continue
                        val m=(data.getShort(y*d.rowStride+x*d.pixelStride).toInt() and 65535)*0.001f
                        if (m !in 0.45f..5.75f) continue
                        sample[0]=((x+0.5f)*dims[0]/depth.width-c[0])*m/f[0]
                        sample[1]=-((y+0.5f)*dims[1]/depth.height-c[1])*m/f[1]
                        sample[2]=-m
                        transform.transformPoint(sample,0,out,0)
                        if (out[1] !in -0.8f..0.45f) continue
                        val col=floor(12f+2*out[0]).toInt()
                        val row=floor(12f+2*out[2]).toInt()
                        if (col in 0..23 && row in 0..23) seen[row*24+col]=true
                    }
                    for (i in seen.indices) if (seen[i]) counts[i]++
                }
            }
            val result=buildString {
                for (i in counts.indices step 4) {
                    var n=0
                    for (b in 0..3) if (counts[i+b]>=3) n=n or (1 shl b)
                    append("0123456789abcdef"[n])
                }
            }
            val total=counts.count { it>=3 }
            activity.runOnUiThread { if (running) report(result,"$total hücre · Bitirmek için Durdur’a dokun.") }
        } catch (_: NotYetAvailableException) {
            // Wait for the next raw image while tracking settles.
        } catch (_: Exception) {
            activity.runOnUiThread {
                if (running) {
                    stop()
                    report("", "Tarama kesildi. Tekrar dene.")
                }
            }
        }
    }
}
