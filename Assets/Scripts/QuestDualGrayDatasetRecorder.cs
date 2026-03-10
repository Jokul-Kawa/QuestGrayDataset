using Meta.XR;
using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
// 如果这里报 PassthroughCameraAccess 找不到，试着取消下面这行注释
// using Meta.XR.MRUtilityKit;

public class QuestDualGrayDatasetRecorder : MonoBehaviour
{
    [Header("Camera Access References")]
    [SerializeField] private PassthroughCameraAccess leftCameraAccess;
    [SerializeField] private PassthroughCameraAccess rightCameraAccess;

    [Header("Buttons")]
    [SerializeField] private OVRInput.RawButton startButton = OVRInput.RawButton.A;
    [SerializeField] private OVRInput.RawButton stopButton = OVRInput.RawButton.B;

    [Header("Capture")]
    [SerializeField] private float captureIntervalSeconds = 1.0f;   // 1 秒 1 帧
    [SerializeField] private bool flipVertically = false;
    [SerializeField] private bool logEachSavedFrame = true;

    private string _rootSaveDir;
    private string _currentDatasetDir;
    private string _leftDir;
    private string _rightDir;
    private string _metaDir;
    private string _indexCsvPath;

    private bool _isRecording = false;
    private float _nextCaptureTime = 0f;
    private int _frameIndex = 0;

    private CameraStreamState _leftState;
    private CameraStreamState _rightState;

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

        public string imageRelativePath;
        public string jsonRelativePath;
        public string datasetName;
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

    [Serializable]
    private class CameraStreamState
    {
        public string name;
        public PassthroughCameraAccess access;
        public RenderTexture stagingRt;
        public bool readbackInFlight;
    }

    private void Awake()
    {
        if (leftCameraAccess == null || rightCameraAccess == null)
        {
            Debug.LogError("[GrayDataset] Please assign both leftCameraAccess and rightCameraAccess in the Inspector.");
        }

        _leftState = new CameraStreamState
        {
            name = "Left",
            access = leftCameraAccess,
            stagingRt = null,
            readbackInFlight = false
        };

        _rightState = new CameraStreamState
        {
            name = "Right",
            access = rightCameraAccess,
            stagingRt = null,
            readbackInFlight = false
        };

        _rootSaveDir = Path.Combine(Application.persistentDataPath, "pca_dataset_dual");
        Directory.CreateDirectory(_rootSaveDir);

        Debug.Log("[GrayDataset] Root save dir = " + _rootSaveDir);
        Debug.Log("[GrayDataset] Root dir exists = " + Directory.Exists(_rootSaveDir));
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
        if (Time.unscaledTime < _nextCaptureTime) return;

        bool leftBusy = _leftState.readbackInFlight;
        bool rightBusy = _rightState.readbackInFlight;

        // 为了让左右两路尽量在同一个采样周期触发，这里要求两边都空闲再一起采
        if (leftBusy || rightBusy) return;

        CaptureOneCamera(_leftState);
        CaptureOneCamera(_rightState);

        _frameIndex++;
        _nextCaptureTime = Time.unscaledTime + captureIntervalSeconds;
    }

    private void StartRecording()
    {
        if (_isRecording) return;

        CreateNewDatasetFolder();

        _frameIndex = 0;
        _isRecording = true;
        _nextCaptureTime = Time.unscaledTime;

        Debug.Log("[GrayDataset] Dual recording START");
        Debug.Log("[GrayDataset] Current dataset dir = " + _currentDatasetDir);
    }

    private void StopRecording()
    {
        if (!_isRecording) return;

        _isRecording = false;
        Debug.Log("[GrayDataset] Dual recording STOP");
    }

    private void CreateNewDatasetFolder()
    {
        string datasetName = "Dataset_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        _currentDatasetDir = Path.Combine(_rootSaveDir, datasetName);

        _leftDir = Path.Combine(_currentDatasetDir, "left");
        _rightDir = Path.Combine(_currentDatasetDir, "right");
        _metaDir = Path.Combine(_currentDatasetDir, "meta");
        _indexCsvPath = Path.Combine(_currentDatasetDir, "index.csv");

        Directory.CreateDirectory(_currentDatasetDir);
        Directory.CreateDirectory(_leftDir);
        Directory.CreateDirectory(_rightDir);
        Directory.CreateDirectory(_metaDir);

        WriteIndexHeaderIfNeeded();
    }

    private void WriteIndexHeaderIfNeeded()
    {
        if (File.Exists(_indexCsvPath)) return;

        string header =
            "frameIndex,cameraPosition,savedUtcTime,timestamp,width,height," +
            "imageRelativePath,jsonRelativePath," +
            "posX,posY,posZ,rotX,rotY,rotZ,rotW," +
            "focalLength,principalPoint,sensorResolution,lensOffset,datasetName";

        File.WriteAllText(_indexCsvPath, header + Environment.NewLine, Encoding.UTF8);
    }

    private void CaptureOneCamera(CameraStreamState state)
    {
        if (state == null || state.access == null)
        {
            Debug.LogError("[GrayDataset] CameraStreamState or access is null.");
            return;
        }

        Texture cameraTexture = state.access.GetTexture();

        if (cameraTexture == null || cameraTexture.width <= 16 || cameraTexture.height <= 16)
        {
            Debug.LogWarning("[GrayDataset] " + state.name + " camera texture not ready yet.");
            return;
        }

        EnsureStagingRenderTexture(state, cameraTexture.width, cameraTexture.height);

        Graphics.Blit(cameraTexture, state.stagingRt);

        //Vector2Int currentResolution = state.access.CurrentResolution;
        //int width = currentResolution.x > 0 ? currentResolution.x : cameraTexture.width;
        //int height = currentResolution.y > 0 ? currentResolution.y : cameraTexture.height;

        int width = cameraTexture.width;
        int height = cameraTexture.height;

        Debug.Log("[GrayDataset] " + state.name +
            " tex=" + cameraTexture.width + "x" + cameraTexture.height +
            " currentRes=" + state.access.CurrentResolution);

        PendingFrame pending = new PendingFrame
        {
            frameIndex = _frameIndex,
            timestamp = state.access.Timestamp.ToString(),
            cameraPosition = state.access.CameraPosition.ToString(),
            width = width,
            height = height,
            pose = state.access.GetCameraPose(),
            focalLength = state.access.Intrinsics.FocalLength.ToString(),
            principalPoint = state.access.Intrinsics.PrincipalPoint.ToString(),
            sensorResolution = state.access.Intrinsics.SensorResolution.ToString(),
            lensOffset = state.access.Intrinsics.LensOffset.ToString()
        };

        state.readbackInFlight = true;

        AsyncGPUReadback.Request(state.stagingRt, 0, TextureFormat.RGBA32, request =>
        {
            OnReadbackComplete(request, pending, state);
        });
    }

    private void EnsureStagingRenderTexture(CameraStreamState state, int width, int height)
    {
        if (state.stagingRt != null &&
            state.stagingRt.width == width &&
            state.stagingRt.height == height)
        {
            return;
        }

        if (state.stagingRt != null)
        {
            state.stagingRt.Release();
            Destroy(state.stagingRt);
        }

        state.stagingRt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
        state.stagingRt.Create();
    }

    private void OnReadbackComplete(AsyncGPUReadbackRequest request, PendingFrame pending, CameraStreamState state)
    {
        try
        {
            if (request.hasError)
            {
                Debug.LogError("[GrayDataset] GPU readback error for " + pending.cameraPosition);
                return;
            }

            if (string.IsNullOrEmpty(_currentDatasetDir))
            {
                Debug.LogError("[GrayDataset] Current dataset directory is null or empty.");
                return;
            }

            var rgba = request.GetData<Color32>();

            int width = pending.width;
            int height = pending.height;

            byte[] gray = new byte[width * height];

            if (!flipVertically)
            {
                int count = Mathf.Min(rgba.Length, gray.Length);
                for (int i = 0; i < count; i++)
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

            Directory.CreateDirectory(_currentDatasetDir);
            Directory.CreateDirectory(_leftDir);
            Directory.CreateDirectory(_rightDir);
            Directory.CreateDirectory(_metaDir);

            string safeNow = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
            string stem = $"{pending.frameIndex:D6}_{safeNow}_{pending.cameraPosition}";

            string imageFileName = stem + ".png";
            string jsonFileName = stem + ".json";

            string imageRelativePath;
            string imagePath;

            if (pending.cameraPosition.Equals("Left", StringComparison.OrdinalIgnoreCase))
            {
                imageRelativePath = Path.Combine("left", imageFileName);
                imagePath = Path.Combine(_leftDir, imageFileName);
            }
            else
            {
                imageRelativePath = Path.Combine("right", imageFileName);
                imagePath = Path.Combine(_rightDir, imageFileName);
            }

            string jsonRelativePath = Path.Combine("meta", jsonFileName);
            string jsonPath = Path.Combine(_metaDir, jsonFileName);

            File.WriteAllBytes(imagePath, pngBytes);

            string datasetName = new DirectoryInfo(_currentDatasetDir).Name;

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
                lensOffset = pending.lensOffset,

                imageRelativePath = NormalizePathForCsv(imageRelativePath),
                jsonRelativePath = NormalizePathForCsv(jsonRelativePath),
                datasetName = datasetName
            };

            File.WriteAllText(jsonPath, JsonUtility.ToJson(metadata, true), Encoding.UTF8);

            AppendIndexRow(metadata);

            if (logEachSavedFrame)
            {
                Debug.Log("[GrayDataset] Saved " + pending.cameraPosition + " frame: " + stem);
                Debug.Log("[GrayDataset] Image path: " + imagePath);
                Debug.Log("[GrayDataset] Json path: " + jsonPath);
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[GrayDataset] Save failed for " + pending.cameraPosition + ": " + e);
        }
        finally
        {
            state.readbackInFlight = false;
        }
    }

    private void AppendIndexRow(FrameMetadata metadata)
    {
        WriteIndexHeaderIfNeeded();

        string row = string.Join(",",
            metadata.frameIndex.ToString(),
            CsvEscape(metadata.cameraPosition),
            CsvEscape(metadata.savedUtcTime),
            CsvEscape(metadata.timestamp),
            metadata.width.ToString(),
            metadata.height.ToString(),
            CsvEscape(metadata.imageRelativePath),
            CsvEscape(metadata.jsonRelativePath),
            metadata.posX.ToString("R"),
            metadata.posY.ToString("R"),
            metadata.posZ.ToString("R"),
            metadata.rotX.ToString("R"),
            metadata.rotY.ToString("R"),
            metadata.rotZ.ToString("R"),
            metadata.rotW.ToString("R"),
            CsvEscape(metadata.focalLength),
            CsvEscape(metadata.principalPoint),
            CsvEscape(metadata.sensorResolution),
            CsvEscape(metadata.lensOffset),
            CsvEscape(metadata.datasetName)
        );

        File.AppendAllText(_indexCsvPath, row + Environment.NewLine, Encoding.UTF8);
    }

    private string CsvEscape(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        bool mustQuote = value.Contains(",") || value.Contains("\"") || value.Contains("\n") || value.Contains("\r");
        value = value.Replace("\"", "\"\"");

        return mustQuote ? $"\"{value}\"" : value;
    }

    private string NormalizePathForCsv(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        return path.Replace("\\", "/");
    }

    private void OnDestroy()
    {
        ReleaseState(_leftState);
        ReleaseState(_rightState);
    }

    private void ReleaseState(CameraStreamState state)
    {
        if (state == null) return;

        if (state.stagingRt != null)
        {
            state.stagingRt.Release();
            Destroy(state.stagingRt);
            state.stagingRt = null;
        }
    }
}