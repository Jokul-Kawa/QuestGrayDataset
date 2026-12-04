<div align="center">

# QuestGrayDataset

**面向 Meta Quest 3 / 3S 的 Passthrough 双目 / 单目灰度图像与 6-DoF 位姿数据集采集工具**

[![Unity](https://img.shields.io/badge/Unity-2022.3.62f3-222222?style=flat-square&logo=unity&logoColor=white)](https://unity.com/)
[![C#](https://img.shields.io/badge/Language-C%23-239120?style=flat-square&logo=csharp&logoColor=white)](#核心脚本说明)
[![Meta XR SDK](https://img.shields.io/badge/Meta%20XR%20SDK-v85.0.0-0467DF?style=flat-square&logo=meta&logoColor=white)](https://developers.meta.com/horizon/)
[![Horizon OS](https://img.shields.io/badge/Horizon%20OS-SDK%2060--85-0EA5E9?style=flat-square)](#环境与权限要求)
[![Target](https://img.shields.io/badge/Device-Meta%20Quest%203%20%2F%203S-6366F1?style=flat-square)](#硬件与环境要求)

[特性亮点](#特性亮点) · [采集管线](#采集管线) · [数据格式](#输出数据格式) · [快速开始](#快速开始) · [核心脚本](#核心脚本说明)

</div>

---

## 项目简介

`QuestGrayDataset` 是一个基于 **Unity + Meta XR All-in-One SDK** 构建的 XR 视觉数据集采集工程，运行于 **Meta Quest 3 / Quest 3S** 设备上。项目直接调用 Horizon OS 的 **Passthrough Camera Access (PCA)** 接口，通过非阻塞 GPU 回读将左右目（或单目）透视摄像头画面转换为标准 8-bit 灰度图（PNG），并同步记录每一帧的 **6-DoF 相机位姿、时间戳与相机内参**，适用于视觉 SLAM、双目深度估计、标定验证与空间计算离线算法研究。

---

## 特性亮点

- **双目同步周期采集**：`QuestDualGrayDatasetRecorder` 同时绑定左右两路 `PassthroughCameraAccess`，仅当左右两路 GPU Readback 均空闲时触发同一周期采样，保证双目帧序号与采集周期对齐。
- **非阻塞 GPU 回读管线**：使用 `Graphics.Blit` 配合 `AsyncGPUReadback.Request` 完成纹理到 CPU 内存的异步回读，降低头显端采集卡顿。
- **标准 8-bit 灰度编码**：按 ITU-R BT.601 亮度公式 `Y = 0.299 R + 0.587 G + 0.114 B` 写入 `TextureFormat.R8` 单通道 PNG，支持 Inspector 一键切换垂直翻转（`flipVertically`）。
- **结构化位姿与内参标注**：每帧输出独立 JSON 元数据，并在会话根目录汇总生成 `index.csv`，完整保留 6-DoF 位姿（位置 + 四元数）、焦距、主点、传感器分辨率与镜头偏移量。
- **即开即用的手柄交互**：自动申请 `Scene` 与 `PassthroughCameraAccess` 权限，支持右手柄 **A 键开始录制 / B 键停止录制**，每次录制自动按 UTC 时间创建独立数据集目录。

---

## 采集管线

```mermaid
flowchart LR
    A["Meta Quest 3 / 3S<br/>Left & Right Passthrough Cameras"] --> B["PassthroughCameraAccess<br/>Texture + Pose + Intrinsics"]
    B --> C["Graphics.Blit<br/>Staging RenderTexture (ARGB32)"]
    C --> D["AsyncGPUReadback<br/>RGBA32 异步回读"]
    D --> E["BT.601 灰度转换<br/>TextureFormat.R8 → PNG"]
    D --> F["位姿与内参封装<br/>Pose + Intrinsics"]
    E --> G["left/ & right/<br/>8-bit Grayscale PNG"]
    F --> H["meta/<br/>Per-Frame JSON"]
    F --> I["index.csv<br/>全量索引表"]
```

---

## 输出数据格式

### 双目采集目录结构（`QuestDualGrayDatasetRecorder`）

数据保存于头显持久化目录：`Application.persistentDataPath/pca_dataset_dual/`

```text
pca_dataset_dual/
└── Dataset_20260310_083015/
    ├── index.csv                                     # 会话级全量帧索引
    ├── left/
    │   └── 000000_20260310_083015_123_Left.png       # 8-bit R8 左目灰度图
    ├── right/
    │   └── 000000_20260310_083015_123_Right.png      # 8-bit R8 右目灰度图
    └── meta/
        ├── 000000_20260310_083015_123_Left.json      # 左目帧元数据
        └── 000000_20260310_083015_123_Right.json     # 右目帧元数据
```

> 单目模式（`QuestGrayDatasetRecorder`）会将 PNG 与 JSON 直接输出至 `Application.persistentDataPath/pca_dataset/`。

### 元数据字段说明（JSON / `index.csv`）

<details>
<summary>点击展开完整字段定义与 JSON 示例</summary>

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `frameIndex` | `int` | 采集周期帧序号（从 `0` 递增，同周期左右目共享同一编号） |
| `cameraPosition` | `string` | 相机位置标识（`Left` / `Right`） |
| `savedUtcTime` | `string` | 写盘时刻 UTC ISO-8601 时间戳 |
| `timestamp` | `string` | `PassthroughCameraAccess.Timestamp` 原始硬件时间戳 |
| `width` / `height` | `int` | 输出灰度图分辨率（像素） |
| `posX` / `posY` / `posZ` | `float` | 相机 3D 位置（Unity 坐标系） |
| `rotX` / `rotY` / `rotZ` / `rotW` | `float` | 相机姿态四元数 |
| `focalLength` | `string` | 相机焦距（`Intrinsics.FocalLength`） |
| `principalPoint` | `string` | 相机主点坐标（`Intrinsics.PrincipalPoint`） |
| `sensorResolution` | `string` | 传感器原始分辨率（`Intrinsics.SensorResolution`） |
| `lensOffset` | `string` | 镜头偏移位姿（`Intrinsics.LensOffset`） |
| `imageRelativePath` / `jsonRelativePath` | `string` | 相对当前数据集目录的图像与 JSON 路径（仅双目模式） |
| `datasetName` | `string` | 数据集会话名（`Dataset_yyyyMMdd_HHmmss`，仅双目模式） |

```json
{
  "frameIndex": 0,
  "savedUtcTime": "2026-03-10T08:30:15.1230000Z",
  "timestamp": "...",
  "cameraPosition": "Left",
  "width": 1280,
  "height": 960,
  "posX": 0.0,
  "posY": 1.45,
  "posZ": 0.0,
  "rotX": 0.0,
  "rotY": 0.0,
  "rotZ": 0.0,
  "rotW": 1.0,
  "focalLength": "(fx, fy)",
  "principalPoint": "(cx, cy)",
  "sensorResolution": "(w, h)",
  "lensOffset": "...",
  "imageRelativePath": "left/000000_20260310_083015_123_Left.png",
  "jsonRelativePath": "meta/000000_20260310_083015_123_Left.json",
  "datasetName": "Dataset_20260310_083015"
}
```

</details>

---

## 硬件与环境要求

| 组件 | 工程配置版本 / 要求 |
| --- | --- |
| **Unity Editor** | `2022.3.62f3c1` |
| **Meta XR All-in-One SDK** | `com.meta.xr.sdk.all` `85.0.0` |
| **XR Plugin** | `com.unity.xr.openxr` `1.14.3` / `com.unity.xr.oculus` `4.5.4` |
| **Horizon OS SDK** | `minSdkVersion: 60` / `targetSdkVersion: 85` |
| **推荐设备** | Meta Quest 3 / Quest 3S（支持 Passthrough Camera Access） |
| **关键 Android 权限** | `horizonos.permission.HEADSET_CAMERA`、`android.permission.CAMERA`、`com.oculus.permission.USE_SCENE` |

---

## 快速开始

### 1. 打开工程并构建部署

1. 使用 **Unity `2022.3.62f3c1`**（安装 Android Build Support）打开本项目。
2. 打开主场景 [`Assets/Main.unity`](./Assets/Main.unity)，确认场景中已正确绑定左右目 `PassthroughCameraAccess` 引用。
3. 在 `Build Settings` 中选择 **Android** 平台并连接 Meta Quest 3 / 3S（已开启开发者模式与 USB 调试），点击 **Build And Run**。
   - 如需直接验证，也可通过 `adb install` 安装 `Builds/` 目录下的预构建测试包。

### 2. 头显内操作采集

1. 首次启动应用时，授权 **空间场景（Scene）** 与 **透视相机访问（Headset Camera / Passthrough Camera Access）** 权限。
2. 按右手柄 **`A` 键**：创建新的 `Dataset_<UTC>` 目录并开始按设定间隔采集（默认 `1.0s / 帧`）。
3. 按右手柄 **`B` 键**：停止当前会话录制。
4. 可在 Unity Inspector 中按需调整以下参数：
   - `captureIntervalSeconds`：采样间隔（秒，默认 `1.0`）
   - `flipVertically`：若导出图像上下颠倒则设为 `true`
   - `logEachSavedFrame`：是否在 `adb logcat` 中逐帧输出保存路径（Tag：`[GrayDataset]`）

### 3. 通过 ADB 导出数据集到电脑

```bash
# 查看录制日志确认实际保存路径
adb logcat -s Unity | grep "\[GrayDataset\]"

# 拉取双目数据集到本地（将 <package_name> 替换为工程 Android 包名）
adb pull /sdcard/Android/data/<package_name>/files/pca_dataset_dual ./pca_dataset_dual
```

---

## 核心脚本说明

| 脚本路径 | 职责说明 |
| --- | --- |
| [`Assets/Scripts/QuestDualGrayDatasetRecorder.cs`](./Assets/Scripts/QuestDualGrayDatasetRecorder.cs) | 双目同步周期灰度图采集器，输出 `left/`、`right/`、`meta/` 与 `index.csv` |
| [`Assets/Scripts/QuestGrayDatasetRecorder.cs`](./Assets/Scripts/QuestGrayDatasetRecorder.cs) | 单目灰度图采集器，依赖同对象挂载 `PassthroughCameraAccess` 组件 |
| [`Assets/Scripts/QuestPcaPermissionOnce.cs`](./Assets/Scripts/QuestPcaPermissionOnce.cs) | 应用启动时单次请求 `Scene` 与 `PassthroughCameraAccess` 运行时权限 |
| [`Assets/Plugins/Android/AndroidManifest.xml`](./Assets/Plugins/Android/AndroidManifest.xml) | Horizon OS SDK 版本声明、Passthrough 特性与相机权限清单 |

---

## 目录结构

```text
QuestGrayDataset/
├── Assets/
│   ├── Main.unity                        # 主采集场景
│   ├── Plugins/Android/
│   │   └── AndroidManifest.xml           # Horizon OS / 相机权限配置
│   ├── Scripts/
│   │   ├── QuestDualGrayDatasetRecorder.cs
│   │   ├── QuestGrayDatasetRecorder.cs
│   │   └── QuestPcaPermissionOnce.cs
│   └── XR/                               # OpenXR / Oculus Loader 与构建配置
├── Builds/                               # 预构建测试 APK
├── Packages/manifest.json                # Unity & Meta XR SDK 依赖清单
└── ProjectSettings/                      # Unity 工程配置
```

---

## 许可证

当前仓库暂未声明开源许可证；如需二次分发或商用，请联系仓库维护者确认授权。
