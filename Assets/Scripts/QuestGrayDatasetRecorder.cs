using Meta.XR;
using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
// 如果这里报 PassthroughCameraAccess 找不到，试着取消下面这行注释
// using Meta.XR.MRUtilityKit;

[RequireComponent(typeof(PassthroughCameraAccess))]
public class QuestGrayDatasetRecorder : MonoBehaviour
{
    [Header("Buttons")]
    [SerializeField] private OVRInput.RawButton startButton = OVRInput.RawButton.A;
    [SerializeField] private OVRInput.RawButton stopButton = OVRInput.RawButton.B;

    [Header("Capture")]
    [SerializeField] private float captureIntervalSeconds = 1.0f;   // 1 秒 1 帧
    [SerializeField] private bool flipVertically = false;           // 如果导出的图像上下颠倒，再改成 true
    [SerializeField] private bool logEachSavedFrame = true;

    private PassthroughCameraAccess _cameraAccess;
    private RenderTexture _stagingRt;

    private string _saveRoot;
    private bool _isRecording = false;
    private bool _readbackInFlight = false;
    private float _nextCaptureTime = 0f;
    private int _frameIndex = 0;

    [Serializable]
    private class FrameMetadata
    {
        public int frameIndex;
        public string savedUtcTime;
        public string timestamp;
        public string cameraPosition;
        public int width;
        public int height;

        public float posX;
        public float posY;
        public float posZ;

        public float rotX;
        public float rotY;
        public float rotZ;
        public float rotW;

        public string focalLength;
        public string principalPoint;
        public string sensorResolution;
        public string lensOffset;
    }

    private struct PendingFrame
    {
        public int frameIndex;
        public string timestamp;
        public string cameraPosition;
        public int width;
        public int height;
        public Pose pose;
        public string focalLength;
        public string principalPoint;
        public string sensorResolution;
        public string lensOffset;
    }

    private void Awake()
    {
        _cameraAccess = GetComponent<PassthroughCameraAccess>();

        _saveRoot = Path.Combine(Application.persistentDataPath, "pca_dataset");
        Directory.CreateDirectory(_saveRoot);

        Debug.Log("[GrayDataset] Save root = " + _saveRoot);
        Debug.Log("[GrayDataset] Save root exists = " + Directory.Exists(_saveRoot));
        Debug.Log("[GrayDataset] A = start recording, B = stop recording");
    }

    private void Update()
    {
        if (OVRInput.GetDown(startButton))
        {
            StartRecording();
        }

        if (OVRInput.GetDown(stopButton))
        {
            StopRecording();
        }

        if (!_isRecording) return;
        if (_readbackInFlight) return;
        if (Time.unscaledTime < _nextCaptureTime) return;

        Texture cameraTexture = _cameraAccess.GetTexture();

        // 相机刚启动时，前几帧可能还没准备好
        if (cameraTexture == null || cameraTexture.width <= 16 || cameraTexture.height <= 16)
        {
            Debug.LogWarning("[GrayDataset] Camera texture not ready yet.");
            _nextCaptureTime = Time.unscaledTime + 0.25f;
            return;
        }

        EnsureStagingRenderTexture(cameraTexture.width, cameraTexture.height);

        // 拷贝当前相机纹理到我们自己的 RT，方便做 GPU Readback
        Graphics.Blit(cameraTexture, _stagingRt);

        Vector2Int currentResolution = _cameraAccess.CurrentResolution;
        int width = currentResolution.x > 0 ? currentResolution.x : cameraTexture.width;
        int height = currentResolution.y > 0 ? currentResolution.y : cameraTexture.height;

        PendingFrame pending = new PendingFrame
        {
            frameIndex = _frameIndex,
            timestamp = _cameraAccess.Timestamp.ToString(),
            cameraPosition = _cameraAccess.CameraPosition.ToString(),
            width = width,
            height = height,
            pose = _cameraAccess.GetCameraPose(),
            focalLength = _cameraAccess.Intrinsics.FocalLength.ToString(),
            principalPoint = _cameraAccess.Intrinsics.PrincipalPoint.ToString(),
            sensorResolution = _cameraAccess.Intrinsics.SensorResolution.ToString(),
            lensOffset = _cameraAccess.Intrinsics.LensOffset.ToString()
        };

        _readbackInFlight = true;

        AsyncGPUReadback.Request(_stagingRt, 0, TextureFormat.RGBA32, request =>
        {
            OnReadbackComplete(request, pending);
        });

        _frameIndex++;
        _nextCaptureTime = Time.unscaledTime + captureIntervalSeconds;
    }

    private void StartRecording()
    {
        if (_isRecording) return;

        _isRecording = true;
        _nextCaptureTime = Time.unscaledTime;

        Debug.Log("[GrayDataset] Recording START");
    }

    private void StopRecording()
    {
        if (!_isRecording) return;

        _isRecording = false;
        Debug.Log("[GrayDataset] Recording STOP");
    }

    private void EnsureStagingRenderTexture(int width, int height)
    {
        if (_stagingRt != null && _stagingRt.width == width && _stagingRt.height == height)
            return;

        if (_stagingRt != null)
        {
            _stagingRt.Release();
            Destroy(_stagingRt);
        }

        _stagingRt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
        _stagingRt.Create();
    }

    private void OnReadbackComplete(AsyncGPUReadbackRequest request, PendingFrame pending)
    {
        try
        {
            if (request.hasError)
            {
                Debug.LogError("[GrayDataset] GPU readback error.");
                return;
            }

            var rgba = request.GetData<Color32>();

            int width = pending.width;
            int height = pending.height;

            byte[] gray = new byte[width * height];

            if (!flipVertically)
            {
                for (int i = 0; i < rgba.Length && i < gray.Length; i++)
                {
                    Color32 c = rgba[i];
                    gray[i] = (byte)(0.299f * c.r + 0.587f * c.g + 0.114f * c.b);
                }
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int srcIndex = y * width + x;
                        int dstIndex = (height - 1 - y) * width + x;

                        if (srcIndex >= rgba.Length || dstIndex >= gray.Length) continue;

                        Color32 c = rgba[srcIndex];
                        gray[dstIndex] = (byte)(0.299f * c.r + 0.587f * c.g + 0.114f * c.b);
                    }
                }
            }

            Texture2D grayTex = new Texture2D(width, height, TextureFormat.R8, false, true);
            grayTex.SetPixelData(gray, 0);
            grayTex.Apply(false, false);

            byte[] pngBytes = grayTex.EncodeToPNG();
            Destroy(grayTex);

            // 再保险一次，确保目录存在
            Directory.CreateDirectory(_saveRoot);

            // 用安全时间格式做文件名，绝不直接用原始 timestamp
            string safeNow = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
            string stem = $"{pending.frameIndex:D6}_{safeNow}_{pending.cameraPosition}";

            string imagePath = Path.Combine(_saveRoot, stem + ".png");
            string jsonPath = Path.Combine(_saveRoot, stem + ".json");

            File.WriteAllBytes(imagePath, pngBytes);

            FrameMetadata metadata = new FrameMetadata
            {
                frameIndex = pending.frameIndex,
                savedUtcTime = DateTime.UtcNow.ToString("o"),
                timestamp = pending.timestamp,
                cameraPosition = pending.cameraPosition,
                width = width,
                height = height,

                posX = pending.pose.position.x,
                posY = pending.pose.position.y,
                posZ = pending.pose.position.z,

                rotX = pending.pose.rotation.x,
                rotY = pending.pose.rotation.y,
                rotZ = pending.pose.rotation.z,
                rotW = pending.pose.rotation.w,

                focalLength = pending.focalLength,
                principalPoint = pending.principalPoint,
                sensorResolution = pending.sensorResolution,
                lensOffset = pending.lensOffset
            };

            File.WriteAllText(jsonPath, JsonUtility.ToJson(metadata, true));

            if (logEachSavedFrame)
            {
                Debug.Log("[GrayDataset] Saved frame: " + stem);
                Debug.Log("[GrayDataset] Image path: " + imagePath);
                Debug.Log("[GrayDataset] Json path: " + jsonPath);
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[GrayDataset] Save failed: " + e);
        }
        finally
        {
            _readbackInFlight = false;
        }
    }

    private void OnDestroy()
    {
        if (_stagingRt != null)
        {
            _stagingRt.Release();
            Destroy(_stagingRt);
        }
    }
}