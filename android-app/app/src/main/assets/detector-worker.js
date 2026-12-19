importScripts('./pose-check.js');
let detector, patch;
self.onmessage=async ({data})=>{
  const {frame}=data;
  try {
    if (!frame) {
      const mp=await import('./vendor/mediapipe/vision_bundle.js');
      const files=await mp.FilesetResolver.forVisionTasks(data.wasmRoot);
      detector=await mp.PoseLandmarker.createFromOptions(files,YankiPose.options(data.pose));
      self.postMessage({ready:true});
      return;
    }
    if (data.ranked && !patch) patch=new OffscreenCanvas(8,8).getContext('2d',{willReadFrequently:true});
    const result=detector.detectForVideo(frame,data.time);
    const detections=result.landmarks.map(points=>
      YankiPose.describe(points,frame,data.threshold,data.ranked && patch)).filter(Boolean);
    self.postMessage({detections});
  } catch(error) {
    self.postMessage({error:String(error)});
  } finally { frame?.close(); }
};
