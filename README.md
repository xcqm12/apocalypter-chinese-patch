# Apocalypter 中文汉化补丁

基于 BepInEx 5 的 [Apocalypter](https://store.steampowered.com/search/?term=Apocalypter)（SawyerK Games，Unity 2020.3.49f1）非官方中文本地化补丁。

> ⚠️ 仅供学习交流使用，请支持正版。本仓库不包含任何游戏本体文件。

## 特性

- **全量文本汉化**：主菜单、HUD、暂停菜单、设置界面、按键绑定表、图鉴/教程、物品/武器/Boss/地点名称等（约 480 条词典）
- **运行时字体注入**：自动创建微软雅黑动态字体，传统 uGUI 文本显示中文时自动切换
- **烘焙贴图重建**：暂停菜单（继续/设置/教程/图鉴/保存游戏/退出到主菜单）在原版中是一整张英文烘焙图，插件用离屏相机把原底图与中文标签合成为新贴图
- **词典热重载**：修改 `zh_dict.tsv` 保存后立即生效，无需重启游戏
- **未译文本自动收集**：屏幕上出现过的未翻译英文自动追加到 `unknown_english.txt`，方便补词典
- **数字模式匹配**：`load game #` 之类的模板可匹配任意编号

## 安装

把本仓库 `game/` 目录下的所有内容复制到游戏根目录（与 `Apocalypter.exe` 同级），然后直接运行游戏。

要求：Windows x64，游戏版本 v2026.11.13（Unity 2020.3.49f1 Mono）。

## 使用与维护

详见 [game/汉化说明.md](game/汉化说明.md)。

补充翻译：游玩中插件会把未翻译英文自动写入 `game/BepInEx/config/unknown_english.txt`，
按 `英文<TAB>中文` 格式追加进 `game/BepInEx/config/zh_dict.tsv` 保存即可立即生效。

## 从源码构建

插件源码在 `source/ChinesePatch.cs`（C# 5 语法，无需安装额外 SDK，Windows 自带编译器即可）：

```cmd
source\build.cmd
```

构建产物输出到 `source/Apocalypter.ChinesePatch.dll`，复制到 `game/BepInEx/plugins/` 即可。

## 目录结构

```
game/
├── BepInEx/
│   ├── core/                  # BepInEx 5.4.23.2 框架（LGPL）
│   ├── plugins/
│   │   └── Apocalypter.ChinesePatch.dll   # 汉化插件
│   └── config/
│       ├── BepInEx.cfg
│       └── zh_dict.tsv        # 中文词典（可自行增改，热重载）
├── winhttp.dll                # BepInEx 入口（Doorstop）
├── doorstop_config.ini
└── 汉化说明.md
source/
├── ChinesePatch.cs            # 插件源码
└── build.cmd                  # 编译脚本
```

## 免责声明

本仓库仅包含汉化工具、文本词典与 BepInEx 框架文件，不包含、不分发任何游戏本体资源。
游戏版权归 SawyerK Games 所有。
