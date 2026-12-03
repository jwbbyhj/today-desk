# 今日课桌

一款面向 Windows 的透明 Liquid Glass 作业清单挂件。它常驻桌面边缘，用学科、作业、步骤、DDL、备注和文件夹快捷入口帮你看清每天要完成的事情。

![今日课桌预览](assets/preview.png)

## 特性

- 深色 Liquid Glass 界面，壁纸直接透入窗口
- 可拖动、调整大小、置顶、切换紧凑模式
- 靠近当前显示器右上角时自动吸附，不会误触全屏
- 按学科整理作业，文件夹按钮直接打开对应目录
- 作业和步骤均支持备注，输入后自动保存
- 步骤全部完成时自动完成作业，也支持手动完成
- 今天、临近截止、逾期状态提示
- 学科、作业和步骤删除后均可从回收站恢复
- 本地 JSON 数据、自动备份、损坏文件恢复
- 单实例运行、系统托盘、开机自动启动
- 所有界面文案、按钮和弹窗使用可编辑的原生 WPF 控件

## 系统要求

- Windows 10 或 Windows 11，64 位
- 无需安装 Node.js、Python、NuGet 或其他 SDK
- 程序使用 Windows 自带的 .NET Framework

## 运行

从 GitHub Releases 下载 `今日课桌.exe`，双击运行。

首次启动会在当前用户的 Windows“启动”目录创建快捷方式。可以在托盘菜单中关闭开机自动启动。

关闭主窗口只会隐藏到托盘。要彻底退出，请右键托盘图标并选择“退出”。

## 使用

1. 点击“＋ 学科”添加学科。
2. 点击学科旁边的文件夹图标，关联该学科的作业目录。
3. 点击“＋ 添加作业”，填写名称、截止日期和初始步骤。
4. 勾选步骤；步骤全部完成时，作业会进入完成区。
5. 点击文档图标为作业或步骤添加备注。
6. 删除的学科、作业和步骤都可以在回收站中恢复。

## 从源码构建

在 Windows PowerShell 中运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

也可以双击 `build.cmd`。

构建脚本会使用系统自带的 C# 编译器生成 `今日课桌.exe`，无需安装 .NET SDK。

## 数据与隐私

数据默认保存在：

```text
%APPDATA%\今日课桌\state.json
```

程序不会联网，也不会上传作业内容。保存时会保留 `state.json.bak`；主文件损坏时优先从备份恢复，并将损坏文件另存。

如果用户数据目录不可写，程序会退回到自身目录下的 `data` 文件夹并给出提示。

## 项目结构

```text
src/TodayDesk.cs       主程序、界面和本地数据逻辑
build.ps1              使用 Windows PowerShell 编译
build.cmd              双击构建入口
assets/preview.png     README 预览图
```

## 许可证

本项目使用 [MIT License](LICENSE) 开源。
