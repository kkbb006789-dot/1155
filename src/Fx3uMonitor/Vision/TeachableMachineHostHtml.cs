namespace Fx3uMonitor.Vision;

/// <summary>
/// 提供 WebView2 載入 Google Teachable Machine (@teachablemachine/image) 的本地端 HTML/JS 頁面。
/// 透過 HTTPS 虛擬主機映射確保 getUserMedia 攝影機權限可於安全上下文中正常執行。
/// </summary>
public static class TeachableMachineHostHtml
{
    public const string VirtualHostName = "teachablemachine.local";

    public static string BuildHtml()
    {
        return """
<!DOCTYPE html>
<html lang="zh-Hant">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Teachable Machine Vision Host</title>
  <style>
    * { box-sizing: border-box; }
    html, body {
      margin: 0;
      padding: 0;
      width: 100%;
      height: 100%;
      background: #111827;
      color: #f3f4f6;
      font-family: "Microsoft JhengHei UI", "Segoe UI", sans-serif;
      overflow: hidden;
      display: flex;
      flex-direction: column;
    }
    .stage {
      flex: 1;
      display: flex;
      align-items: center;
      justify-content: center;
      position: relative;
      padding: 8px;
      min-height: 0;
    }
    canvas {
      max-width: 100%;
      max-height: 100%;
      border-radius: 8px;
      background: #1f2937;
      border: 1px solid #374151;
      object-fit: contain;
    }
    .placeholder {
      position: absolute;
      text-align: center;
      color: #9ca3af;
      font-size: 14px;
      line-height: 1.6;
      padding: 16px;
      pointer-events: none;
    }
    .badge {
      position: absolute;
      top: 14px;
      left: 14px;
      background: rgba(17, 24, 39, 0.82);
      border: 1px solid #4b5563;
      color: #e5e7eb;
      padding: 4px 10px;
      border-radius: 999px;
      font-size: 12px;
    }
  </style>
  <script src="https://cdn.jsdelivr.net/npm/@tensorflow/tfjs@1.7.4/dist/tf.min.js"></script>
  <script src="https://cdn.jsdelivr.net/npm/@teachablemachine/image@0.8.5/dist/teachablemachine-image.min.js"></script>
</head>
<body>
  <div class="stage">
    <canvas id="previewCanvas" width="320" height="320"></canvas>
    <div id="placeholder" class="placeholder">
      請先載入 Google Teachable Machine 模型<br/>
      支援即時攝影機辨識或上傳圖片測試
    </div>
    <div id="statusBadge" class="badge">待命中</div>
  </div>

  <script>
    const canvas = document.getElementById("previewCanvas");
    const ctx = canvas.getContext("2d");
    const placeholder = document.getElementById("placeholder");
    const statusBadge = document.getElementById("statusBadge");

    let model = null;
    let webcam = null;
    let isWebcamRunning = false;
    let isMirror = true;
    let rafId = null;
    let lastInferMs = 0;
    const INFER_INTERVAL_MS = 140;

    function postToHost(payload) {
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(JSON.stringify(payload));
      }
    }

    function setBadge(text) {
      statusBadge.textContent = text;
    }

    function ensureLibrariesLoaded() {
      if (typeof tf === "undefined" || typeof tmImage === "undefined") {
        throw new Error("無法載入 TensorFlow.js 或 @teachablemachine/image 函式庫，請確認網路連線。");
      }
    }

    window.tmHost = {
      async loadModel(baseUrl) {
        try {
          ensureLibrariesLoaded();
          this.stopWebcam();
          setBadge("載入模型中...");
          placeholder.style.display = "block";
          placeholder.textContent = "正在下載並初始化 Teachable Machine 模型...";

          const normalized = baseUrl.endsWith("/") ? baseUrl : baseUrl + "/";
          const modelUrl = normalized + "model.json";
          const metadataUrl = normalized + "metadata.json";

          const metaResp = await fetch(metadataUrl);
          if (!metaResp.ok) {
            throw new Error(`無法讀取 metadata.json (HTTP ${metaResp.status})`);
          }
          const metadata = await metaResp.json();

          model = await tmImage.load(modelUrl, metadataUrl);
          const labels = model.getClassLabels ? model.getClassLabels() : (metadata.labels || []);

          setBadge("模型已就緒");
          placeholder.textContent = "模型載入完成，請啟動攝影機或選擇圖片測試";

          postToHost({
            type: "modelLoaded",
            url: normalized,
            modelName: metadata.modelName || "tm-image-model",
            labels: labels,
            imageSize: metadata.imageSize || 224,
            tmVersion: metadata.tmVersion || "",
            tfjsVersion: metadata.tfjsVersion || "",
            packageName: metadata.packageName || ""
          });
        } catch (err) {
          setBadge("模型載入失敗");
          placeholder.style.display = "block";
          placeholder.textContent = "模型載入失敗：" + (err?.message || err);
          postToHost({
            type: "error",
            message: err?.message || String(err)
          });
        }
      },

      async startWebcam(mirror = true) {
        try {
          if (!model) {
            throw new Error("請先載入 Teachable Machine 模型。");
          }

          isMirror = !!mirror;
          this.stopWebcam();

          setBadge("啟動攝影機...");
          webcam = new tmImage.Webcam(320, 320, isMirror);
          await webcam.setup();
          await webcam.play();

          canvas.width = webcam.canvas.width;
          canvas.height = webcam.canvas.height;
          placeholder.style.display = "none";
          isWebcamRunning = true;
          setBadge("攝影機辨識中");

          postToHost({ type: "webcamState", running: true });
          loopWebcam();
        } catch (err) {
          isWebcamRunning = false;
          setBadge("攝影機啟動失敗");
          postToHost({
            type: "error",
            message: "攝影機啟動失敗：" + (err?.message || err)
          });
          postToHost({ type: "webcamState", running: false });
        }
      },

      stopWebcam() {
        if (rafId !== null) {
          cancelAnimationFrame(rafId);
          rafId = null;
        }
        if (webcam) {
          try { webcam.stop(); } catch (_) {}
          webcam = null;
        }
        if (isWebcamRunning) {
          isWebcamRunning = false;
          setBadge(model ? "模型已就緒" : "待命中");
          postToHost({ type: "webcamState", running: false });
        }
      },

      setMirror(mirror) {
        isMirror = !!mirror;
        if (isWebcamRunning) {
          this.startWebcam(isMirror);
        }
      },

      async predictImageDataUrl(dataUrl) {
        try {
          if (!model) {
            throw new Error("請先載入 Teachable Machine 模型。");
          }
          this.stopWebcam();
          setBadge("圖片推論中...");

          const img = new Image();
          img.onload = async () => {
            try {
              const size = 320;
              canvas.width = size;
              canvas.height = size;
              ctx.fillStyle = "#111827";
              ctx.fillRect(0, 0, size, size);

              const scale = Math.min(size / img.width, size / img.height);
              const w = img.width * scale;
              const h = img.height * scale;
              const x = (size - w) / 2;
              const y = (size - h) / 2;
              ctx.drawImage(img, x, y, w, h);

              placeholder.style.display = "none";
              const predictions = await model.predict(img);
              setBadge("單張圖片辨識完成");
              postToHost({
                type: "prediction",
                source: "image",
                predictions: predictions.map(p => ({
                  className: p.className,
                  probability: p.probability
                }))
              });
            } catch (err) {
              setBadge("推論失敗");
              postToHost({ type: "error", message: "圖片推論失敗：" + (err?.message || err) });
            }
          };
          img.onerror = () => {
            setBadge("圖片讀取失敗");
            postToHost({ type: "error", message: "無法解碼所選圖片檔案。" });
          };
          img.src = dataUrl;
        } catch (err) {
          postToHost({ type: "error", message: err?.message || String(err) });
        }
      }
    };

    async function loopWebcam() {
      if (!isWebcamRunning || !webcam) {
        return;
      }

      webcam.update();
      ctx.drawImage(webcam.canvas, 0, 0, canvas.width, canvas.height);

      const now = performance.now();
      if (model && now - lastInferMs >= INFER_INTERVAL_MS) {
        lastInferMs = now;
        try {
          const predictions = await model.predict(webcam.canvas);
          postToHost({
            type: "prediction",
            source: "webcam",
            predictions: predictions.map(p => ({
              className: p.className,
              probability: p.probability
            }))
          });
        } catch (err) {
          postToHost({ type: "error", message: "即時推論錯誤：" + (err?.message || err) });
        }
      }

      rafId = requestAnimationFrame(loopWebcam);
    }

    postToHost({ type: "hostReady" });
  </script>
</body>
</html>
""";
    }
}
