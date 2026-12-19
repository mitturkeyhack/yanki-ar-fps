// Used by both the WebView fallback and the background worker.
globalThis.YankiPose = (() => {
  function options(modelAssetPath,delegate='CPU') {
    return {baseOptions:{modelAssetPath,delegate},runningMode:'VIDEO',numPoses:4,
      minPoseDetectionConfidence:.62,minPosePresenceConfidence:.72,
      minTrackingConfidence:.65,outputSegmentationMasks:false};
  }
  function describe(points,frame,threshold,patch) {
    const width=frame.videoWidth||frame.width, height=frame.videoHeight||frame.height;
    const visible=(p,v)=>p && p.visibility>=v && p.x>=0 && p.x<=1 && p.y>=0 && p.y<=1;
    const level=threshold===.7 || threshold===.9 ? threshold : .8;
    const [nose,a,b,c,d]=[0,11,12,23,24].map(i=>points[i]);
    if (![a,b,c,d].every(p=>visible(p,level)) || !visible(nose,level-.12) ||
        ![2,5,7,8].some(i=>visible(points[i],level-.15)) ||
        ![13,14,25,26].some(i=>visible(points[i],level-.22))) return null;
    const x=(a.x+b.x)*width/2, y=(a.y+b.y)*height/2;
    const hx=(c.x+d.x)*width/2, hy=(c.y+d.y)*height/2;
    const w=Math.abs(a.x-b.x)*width, h=hy-y, hips=Math.abs(c.x-d.x)*width;
    const nx=nose.x*width, ny=nose.y*height;
    if (w<14 || h<20 || h<height*.055 || w/h<.32 || w/h>1.55 ||
        hips<w*.24 || hips>w*1.35 || (a.x-b.x)*(c.x-d.x)<=0 ||
        Math.abs(a.y-b.y)*height>h*.45 || Math.abs(c.y-d.y)*height>h*.42 ||
        Math.abs(hx-x)>h*.62 || y-ny<h*.09 || y-ny>h*.86 ||
        Math.abs(nx-x)>w*.86) return null;
    const mx=(x+hx)/2, my=(y+hy)/2;
    let rgb;
    if (patch) {
      patch.drawImage(frame,mx-w*.22,my-h*.22,w*.44,h*.44,0,0,8,8);
      const pixels=patch.getImageData(0,0,8,8).data;
      rgb=[0,1,2].map(channel=>{
        const values=[];
        for(let i=channel;i<pixels.length;i+=4)values.push(pixels[i]);
        return values.sort((a,b)=>a-b)[32];
      });
    }
    const box=(cx,cy,w,h)=>({originX:cx-w/2,originY:cy-h/2,width:w,height:h});
    const headSize=Math.min(.5*w,.41*h);
    return {verified:true,boundingBox:box(mx,my,w*.94,h*.98),
      head:box(nx,ny,headSize,headSize),rgb};
  }
  return {describe,options};
})();
