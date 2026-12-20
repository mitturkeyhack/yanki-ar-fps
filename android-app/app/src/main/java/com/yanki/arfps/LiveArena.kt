package com.yanki.arfps

import android.app.Activity
import android.opengl.GLES11Ext
import android.opengl.GLES20.*
import android.opengl.GLSurfaceView
import android.os.SystemClock
import android.view.ViewGroup
import com.google.ar.core.*
import com.google.ar.core.exceptions.NotYetAvailableException
import java.nio.*
import javax.microedition.khronos.egl.EGLConfig
import javax.microedition.khronos.opengles.GL10
import kotlin.math.*

/** Single camera owner. Both the full-size preview and the local vision input use
 * the same display transform. The renderer never sends camera data over the network. */
class LiveArena(private val activity:Activity, private val parent:ViewGroup,
                private val signal:(String)->Unit):GLSurfaceView.Renderer {
    private var session:Session?=null
    private var surface:GLSurfaceView?=null
    @Volatile private var alive=false
    @Volatile private var action=0
    @Volatile private var image:ByteArray?=null
    @Volatile private var imageAt=0L
    private var a:Anchor?=null
    private var b:Anchor?=null
    private var w=1
    private var h=1
    private var cameraTexture=0
    private var program=0
    private var pos=0
    private var uv=0
    private var lastPose=0L
    private var lastFrame=0L
    private var lastGrid=0L
    private var lastCloud=0L
    private var lastMsg=""
    private var pixels:ByteBuffer?=null
    private val levels=IntArray(576)
    private val pending=IntArray(576)
    private val seen=LongArray(576)
    private val corners=floatArrayOf(-1f,-1f,1f,-1f,-1f,1f,1f,1f)
    private fun buffer()=ByteBuffer.allocateDirect(32).order(ByteOrder.nativeOrder()).asFloatBuffer()
    private val screen=buffer().apply{put(corners);rewind()}
    private val flipped=buffer().apply{put(floatArrayOf(-1f,1f,1f,1f,-1f,-1f,1f,-1f));rewind()}
    private val tex=buffer()
    private fun emit(s:String) {
        if(s==lastMsg && !s.startsWith("p,"))return
        lastMsg=s
        activity.runOnUiThread {if(alive)signal(s)}
    }
    fun command(value:Int){ action=value }
    fun takeFrame():ByteArray? {
        val value=image ?: return null
        if(SystemClock.elapsedRealtime()-imageAt>190)return null
        image=null
        return value
    }
    fun start(){
        try{
            val s=Session(activity)
            session=s
            s.configure(Config(s).apply {
                planeFindingMode=Config.PlaneFindingMode.HORIZONTAL
                lightEstimationMode=Config.LightEstimationMode.DISABLED
                updateMode=Config.UpdateMode.BLOCKING
            })
            s.resume()
            alive=true
            val gl=GLSurfaceView(activity)
            surface=gl
            gl.setEGLContextClientVersion(2)
            gl.setRenderer(this)
            parent.addView(gl,0,ViewGroup.LayoutParams(-1,-1))
            gl.onResume()
        }catch(_:Exception){stop();signal("fallback")}
    }
    fun stop(){
        alive=false
        surface?.let {it.onPause();parent.removeView(it)}
        surface=null
        image=null
        try{a?.detach();b?.detach();session?.pause()}catch(_:Exception){}
        val old=session
        session=null
        if(old!=null) Thread{try{old.close()}catch(_:Exception){}}.start()
    }
    private fun shader(type:Int,src:String):Int {
        val id=glCreateShader(type)
        glShaderSource(id,src);glCompileShader(id)
        val ok=IntArray(1)
        glGetShaderiv(id,GL_COMPILE_STATUS,ok,0)
        check(ok[0]!=0)
        return id
    }
    override fun onSurfaceCreated(gl:GL10?,config:EGLConfig?){
        try{
            val ids=IntArray(1)
            glGenTextures(1,ids,0)
            val target=GLES11Ext.GL_TEXTURE_EXTERNAL_OES
            glActiveTexture(GL_TEXTURE0);glBindTexture(target,ids[0])
            glTexParameteri(target,GL_TEXTURE_MIN_FILTER,GL_LINEAR)
            glTexParameteri(target,GL_TEXTURE_MAG_FILTER,GL_LINEAR)
            glTexParameteri(target,GL_TEXTURE_WRAP_S,GL_CLAMP_TO_EDGE)
            glTexParameteri(target,GL_TEXTURE_WRAP_T,GL_CLAMP_TO_EDGE)
            cameraTexture=ids[0]
            session?.setCameraTextureName(cameraTexture)
            program=glCreateProgram()
            glAttachShader(program,shader(GL_VERTEX_SHADER,"attribute vec2 p,t;varying vec2 v;void main(){v=t;gl_Position=vec4(p,0.,1.);}"))
            glAttachShader(program,shader(GL_FRAGMENT_SHADER,"#extension GL_OES_EGL_image_external : require\nprecision mediump float;varying vec2 v;uniform samplerExternalOES cam;void main(){gl_FragColor=texture2D(cam,v);}"))
            glLinkProgram(program)
            val ok=IntArray(1)
            glGetProgramiv(program,GL_LINK_STATUS,ok,0);check(ok[0]!=0)
            pos=glGetAttribLocation(program,"p");uv=glGetAttribLocation(program,"t")
            glDisable(GL_DEPTH_TEST)
        }catch(_:Exception){emit("fallback")}
    }
    @Suppress("DEPRECATION")
    override fun onSurfaceChanged(gl:GL10?,width:Int,height:Int){
        w=width;h=height
        session?.setDisplayGeometry(activity.windowManager.defaultDisplay.rotation,w,h)
    }
    private fun draw(vertices:FloatBuffer,width:Int,height:Int){
        glViewport(0,0,width,height)
        glUseProgram(program)
        vertices.rewind();tex.rewind()
        glVertexAttribPointer(pos,2,GL_FLOAT,false,0,vertices)
        glVertexAttribPointer(uv,2,GL_FLOAT,false,0,tex)
        glEnableVertexAttribArray(pos);glEnableVertexAttribArray(uv)
        glDrawArrays(GL_TRIANGLE_STRIP,0,4)
    }
    override fun onDrawFrame(gl:GL10?){
        if(!alive)return
        try{
            val f=session?.update()?:return
            if(f.timestamp==0L)return
            glActiveTexture(GL_TEXTURE0);glBindTexture(GLES11Ext.GL_TEXTURE_EXTERNAL_OES,cameraTexture)
            screen.rewind();tex.rewind()
            f.transformCoordinates2d(Coordinates2d.OPENGL_NORMALIZED_DEVICE_COORDINATES,screen,Coordinates2d.TEXTURE_NORMALIZED,tex)
            val now=SystemClock.elapsedRealtime()
            if(now-lastFrame>=95 && (image==null || now-imageAt>280)){
                val width=min(512,w)
                val height=max(1,width*h/w)
                val size=width*height*4
                val buf=pixels?.takeIf{it.capacity()==size}?:ByteBuffer.allocateDirect(size).also{pixels=it}
                draw(flipped,width,height)
                buf.rewind()
                glReadPixels(0,0,width,height,GL_RGBA,GL_UNSIGNED_BYTE,buf)
                val bytes=ByteArray(8+size)
                ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN).putInt(width).putInt(height)
                buf.rewind();buf.get(bytes,8,size)
                imageAt=now;image=bytes;lastFrame=now
            }
            draw(screen,w,h)
            if(now-lastPose<115 && action==0)return
            lastPose=now
            track(f,now)
        }catch(_:Exception){emit("fallback")}
    }
    private fun track(f:Frame,now:Long){
        val choice=action;action=0
        if(choice==2){
            a?.detach();b?.detach();a=null;b=null
            levels.fill(0);pending.fill(0);seen.fill(0)
        }
        val cam=f.camera
        if(cam.trackingState!=TrackingState.TRACKING){emit("lost");return}
        if(choice==1 && b==null){
            val hit=f.hitTest(w*.5f,h*.5f).firstOrNull{
                val plane=it.trackable as? Plane
                plane!=null && plane.type==Plane.Type.HORIZONTAL_UPWARD_FACING &&
                  plane.isPoseInPolygon(it.hitPose) && cam.pose.ty()-it.hitPose.ty()>.4f
            }
            if(hit==null){emit("floor");return}
            val first=a
            if(first==null){a=hit.createAnchor();emit("second");return}
            val u=first.pose;val v=hit.hitPose
            if(abs(u.ty()-v.ty())>.18f || hypot(u.tx()-v.tx(),u.tz()-v.tz()) !in 1f..5f){emit("apart");return}
            b=hit.createAnchor()
        }
        val one=a ?:run{emit("first");return}
        val two=b ?:run{emit("second");return}
        if(one.trackingState!=TrackingState.TRACKING || two.trackingState!=TrackingState.TRACKING){emit("lost");return}
        val o=one.pose;val t=two.pose
        val len=hypot(t.tx()-o.tx(),t.tz()-o.tz())
        if(len<.7f || abs(o.ty()-t.ty())>.3f){emit("lost");return}
        val fx=(t.tx()-o.tx())/len;val fz=(t.tz()-o.tz())/len
        fun right(x:Float,z:Float)=-fz*(x-o.tx())+fx*(z-o.tz())
        fun forward(x:Float,z:Float)=fx*(x-o.tx())+fz*(z-o.tz())
        val p=cam.pose
        val z=p.getZAxis()
        val heading=atan2(fz*z[0]-fx*z[2],-fx*z[0]-fz*z[2])
        var grid=""
        if(now-lastGrid>=1000){
            lastGrid=now
            try{
                f.acquirePointCloud().use { cloud->
                    if(cloud.timestamp!=lastCloud){
                        lastCloud=cloud.timestamp
                        val points=cloud.points
                        val peak=IntArray(576)
                        while(points.remaining()>=4){
                            val x=points.get();val y=points.get()-o.ty();val zz=points.get();val q=points.get()
                            if(q<.55f || y !in .25f..2.5f)continue
                            val col=floor(12f+2*right(x,zz)).toInt()
                            val row=floor(12f-2*forward(x,zz)).toInt()
                            if(col in 0..23 && row in 0..23){
                                val i=row*24+col
                                peak[i]=max(peak[i],(y*4).roundToInt())
                            }
                        }
                        for(i in peak.indices) {
                            if(peak[i]>0){
                                if(abs(peak[i]-pending[i])<=1 && pending[i]>0){levels[i]=peak[i];seen[i]=now}
                                pending[i]=peak[i]
                            }else pending[i]=0
                        }
                    }
                }
            }catch(_:NotYetAvailableException){}
            grid=buildString{for(i in levels.indices)append("0123456789a"[if(now-seen[i]<15000)levels[i] else 0])}
        }
        fun cm(m:Float)=(m*100).roundToInt()
        emit("p,"+listOf(cm(right(p.tx(),p.tz())),cm(p.ty()-o.ty()),cm(forward(p.tx(),p.tz())),cm(heading),cm(len)).joinToString(",")+","+grid)
    }
}
