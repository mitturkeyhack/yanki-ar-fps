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
    // One canvas read for four torso regions and two upper thighs.
    const upper=[], lower=[];
    if (patch) {
      const sample=(i,cx,cy,r)=>{
        if (cx-r<0 || cy-r<0 || cx+r>=width || cy+r>=height || r<1) return false;
        patch.drawImage(frame,cx-r,cy-r,2*r,2*r,(i%2)*4,Math.floor(i/2)*4,4,4);
        return true;
      };
      let top=true, legs=true;
      for(let i=0;i<4;i++){
        const t=i<2 ? .29 : .65;
        if (!sample(i,x+(hx-x)*t+(i%2?1:-1)*w*.15,y+h*t,Math.min(w*.1,h*.105))) top=false;
      }
      for(let i=0;i<2;i++){
        const hip=points[23+i], knee=points[25+i];
        if (!visible(knee,.68) || knee.y<=hip.y+.08*h/height ||
            !sample(4+i,(hip.x*.65+knee.x*.35)*width,(hip.y*.65+knee.y*.35)*height,
              Math.min(hips*.16,h*.09))) legs=false;
      }
      const pixels=patch.getImageData(0,0,8,12).data;
      function median(i) {
        return [0,1,2].map(ch=>{
          const values=[];
          for(let j=0;j<16;j++){
            const px=(i%2)*4+j%4, py=Math.floor(i/2)*4+Math.floor(j/4);
            values.push(pixels[4*(py*8+px)+ch]);
          }
          return values.sort((a,b)=>a-b)[8];
        });
      }
      if (top) for(let i=0;i<4;i++) upper.push(median(i));
      if (legs) lower.push(median(4),median(5));
    }
    const box=(cx,cy,w,h)=>({originX:cx-w/2,originY:cy-h/2,width:w,height:h});
    const headSize=Math.min(.5*w,.41*h);
    return {verified:true,boundingBox:box(mx,my,w*.94,h*.98),
      head:box(nx,ny,headSize,headSize),upper,lower,points};
  }
  function analyze(landmarks,frame,threshold,patch) {
    const detections=landmarks.map(points=>describe(points,frame,threshold,patch));
    // A partially hidden second player must never leave a clear shot behind them.
    return {detections:detections.filter(Boolean),uncertain:detections.includes(null)};
  }
  return {describe,options,analyze};
})();
