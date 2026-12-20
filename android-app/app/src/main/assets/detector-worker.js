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
    if (!patch) patch=new OffscreenCanvas(8,12).getContext('2d',{willReadFrequently:true});
    const result=detector.detectForVideo(frame,data.time);
    self.postMessage(YankiPose.analyze(result.landmarks,frame,data.threshold,patch));
  } catch(error) {
    self.postMessage({error:String(error)});
  } finally { frame?.close(); }
};
