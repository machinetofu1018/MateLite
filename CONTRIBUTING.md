# 贡献与开发指南

欢迎提交 Issue 与 Pull Request！反馈性能或兼容性问题时，请附带：
- CPU / GPU 型号与 Windows 版本；
- 抖音直播伴侣版本号、输出分辨率/帧率/编码器；
- 是否开启 VTube Studio / NVIDIA 面捕 / RTSS；
- 问题复现步骤及「极速验证」导出的脱敏报告（分享前请确认不包含个人敏感路径或推流信息）。

## 本地构建与自检

修改源码后，运行以下命令编译并执行非破坏自动化自检：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\src\build.ps1
.\MateLiteSuite.exe --test
```

确认无 `test-failure.txt` 且 `selftest-report.txt` 全部 `[OK]` 后再提交代码。
