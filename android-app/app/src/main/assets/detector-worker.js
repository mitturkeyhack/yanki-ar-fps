// One model per worker. Camera pixels and pose landmarks stay on the device.
let detector, threshold, pose, patch;
function describe(points, frame) {
  const [a,b,c,d]=[11,12,23,24].map(i=>points[i]);
  if (![a,b,c,d].every(p=>p && p.visibility>=.65)) return null;
  const midX=(a.x+b.x+c.x+d.x)*.25, midY=(a.y+b.y+c.y+d.y)*.25;
  const w=Math.abs(a.x-b.x), h=Math.abs(a.y+b.y-c.y-d.y)*.5;
  if (w*frame.width<16 || h*frame.height<18 || midX<w*.23 || midY<h*.25 ||
      midX>1-w*.23 || midY>1-h*.25) return null;
  patch.drawImage(frame,(midX-w*.23)*frame.width,(midY-h*.25)*frame.height,
    w*.46*frame.width,h*.5*frame.height,0,0,8,8);
  const pixels=patch.getImageData(0,0,8,8).data;
  const rgb=[0,1,2].map(channel=>{
    const values=[];
    for(let i=channel;i<pixels.length;i+=4)values.push(pixels[i]);
    return values.sort((x,y)=>x-y)[32];
  });
  // Only the visible torso can register in competitive mode.
  return {boundingBox:{originX:(midX-w*.47)*frame.width,originY:(midY-h*.48)*frame.height,
    width:w*.94*frame.width,height:h*.96*frame.height},rgb};
}
self.onmessage = async ({data}) => {
  const {frame} = data;
  try {
    if (!frame) {
      const mp = await import('./vendor/mediapipe/vision_bundle.js');
      const files = await mp.FilesetResolver.forVisionTasks(data.wasmRoot);
      pose=!!data.pose;
      if(pose) {
        patch=new OffscreenCanvas(8,8).getContext('2d',{willReadFrequently:true});
        detector=await mp.PoseLandmarker.createFromOptions(files,{
          baseOptions:{modelAssetPath:data.pose,delegate:'CPU'},runningMode:'VIDEO',
          numPoses:4,minPoseDetectionConfidence:.55,minPosePresenceConfidence:.6,
          minTrackingConfidence:.6,outputSegmentationMasks:false
        });
      } else {
        detector = await mp.ObjectDetector.createFromOptions(files, data.options);
        threshold = data.options.scoreThreshold;
      }
      self.postMessage({ready: true});
      return;
    }
    if (!pose && data.threshold !== threshold) {
      await detector.setOptions({scoreThreshold: data.threshold});
      threshold = data.threshold;
    }
    const result=detector.detectForVideo(frame,data.time);
    const detections=pose ? result.landmarks.map(p=>describe(p,frame)).filter(Boolean) : result.detections;
    self.postMessage({detections});
  } catch (error) {
    self.postMessage({error: String(error)});
  } finally {
    frame?.close();
  }
};
