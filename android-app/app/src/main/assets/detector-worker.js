// Classic worker: the offline MediaPipe WASM loader can use importScripts.
let detector;
let threshold;
self.onmessage = async ({data}) => {
  const {frame} = data;
  try {
    if (!frame) {
      const mp = await import('./vendor/mediapipe/vision_bundle.js');
      const files = await mp.FilesetResolver.forVisionTasks(data.wasmRoot);
      detector = await mp.ObjectDetector.createFromOptions(files, data.options);
      threshold = data.options.scoreThreshold;
      self.postMessage({ready: true});
      return;
    }
    if (data.threshold !== threshold) {
      await detector.setOptions({scoreThreshold: data.threshold});
      threshold = data.threshold;
    }
    const {detections} = detector.detectForVideo(frame, data.time);
    self.postMessage({detections});
  } catch (error) {
    self.postMessage({error: String(error)});
  } finally {
    frame?.close();
  }
};
