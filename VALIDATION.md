# 构建与验证

在独立 Windows 测试环境中使用本源码包，避免挂载日常用户数据目录。下列命令是复现步骤，不代表某台机器的实测结果。

## 离线检查

1. 准备 .NET Framework 4.8、WPF 和对应的 64 位编译器。断开网络，在空目录解压并核对依赖。
2. 在 PowerShell 中逐行执行以下命令。每条命令退出码应为 0，遇到错误请停止检查。

```powershell
.\build.cmd
.\check.cmd
.\button-test.cmd
.\WpfCheck.exe --layout
```

3. 预期生成三个 EXE。布局测试应输出 PASS，覆盖示例账号、三套主题、宽窄布局和页面切换。

**请保留 `--layout` 参数。** 无参数运行 WpfCheck 会进入官方网页登录测试。Check 中部分诊断命令会读取或修改实际配置，不能作为无副作用的通用测试运行。

## 可选示例预览

以下命令在当前目录生成或覆盖 `panel-preview.png`，使用虚构账号。主题可选 `dark`、`white`、`nature`。

```powershell
.\CodexSwitcher.exe --render 490 576 100 0 nature
```

两个 CJS 文件为额外的集成测试源码，需要支持 node:sqlite 的 Node.js 环境。对话连续性测试还需要独立安装的官方 CLI。它们不属于上述离线布局验收。
