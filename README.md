# Wordshelf

Wordshelf 是一款本地优先的单词学习应用，基于 Godot 4.7 + C# 开发。用于管理个人词库、查询单词、按三轮记忆法学习新词，并按计划复习。

- 已配置平台：Windows、Android（iOS 需在 macOS 上另行配置导出）
- 引擎：Godot 4.7 .NET，渲染器 GL Compatibility
- 许可：MIT

## 功能

- **多词典管理**：导入 JSON 词典后生成独立词典，可切换、重命名、查看单词目录、删除；默认的「我的词典」不可删除。
- **双向查询**：支持英译中、中译英与自动识别；优先读取本地缓存，未命中时再调用 AI。
- **AI 补全**：兼容 OpenAI 格式的接口，可补全音标、释义、近义词、词组搭配、例句、派生词；项目不内置任何 API Key。
- **离线词库**：仓库内置基础词库；可选接入 ECDICT 离线词库，按考试标签与高频词生成精简数据库。
- **三轮学习**：四选一选释义 → 看英文判断是否认识 → 看音标与释义回想；任意一轮不认识则重置回第一轮，全部通过后进入复习池。
- **复习计划**：支持错词复习与全量复习，可配置复习开始时间、每日上限；复习中不认识的单词就地重新学习。
- **界面与外观**：竖屏为主、宽屏内容限宽居中；支持纯色、自定义图片、内置背景三种背景模式；全局玻璃质感主题。

## 快速开始

环境要求：

- Godot 4.7 .NET 版（普通版不带 C# 支持）
- .NET SDK 9.0
- Windows 10/11；构建 Android 版本还需要 Android SDK 与 Godot 导出模板

步骤：

1. 使用 Godot 4.7 .NET 导入本目录下的 `project.godot`。
2. 等待 C# 项目还原完成后按 F5 运行。
3. 首次使用进入「设置 → AI 接口」，填写兼容 OpenAI 格式的接口地址、密钥与模型。

命令行编译校验：

```bash
dotnet build
```

## 导出

- Windows：使用导出预设 `Windows Desktop`。
- Android：使用导出预设 `Android`，默认输出到 `build/Wordshelf.apk`。
- 发布到应用商店前，需要在导出设置中配置自己的 release keystore。keystore 与密码不要提交到仓库，`*.keystore`、`*.jks` 已被忽略。

## 数据与接口

- 所有 AI 接口配置保存在本机 `user://` 中，不会写入仓库。
- Windows 数据目录：`%APPDATA%\Godot\app_userdata\Wordshelf\`
- 查询结果会自动写入本地词库缓存，相同查询不会重复请求外部接口。
- 离线词库首次启动时会从 `res://assets/data/` 复制到用户数据目录，以兼容 Android、iOS 无法直接读取包内文件的情况。

## 离线词库

- `assets/data/base_dict.json`：随仓库提供的基础词库。
- `assets/data/ecdict.db`：由 ECDICT 生成的精简 SQLite 词库，体积较大，不提交到仓库。需要时按以下步骤本地生成：

```bash
# 1. 从 https://github.com/skywind3000/ECDICT 下载 ecdict.csv，放到 tools/ 目录
# 2. 生成精简词库（默认收录考试标签与高频词）
python tools/build_ecdict.py

# 或生成全量词库
python tools/build_ecdict.py --all
```

原始 CSV、生成的数据库与批处理中间文件均已在 `.gitignore` 中排除。

## 项目结构

目录组成、自动加载单例、场景结构与数据持久化的详细说明见 [docs/结构说明.md](docs/结构说明.md)。

## 许可

- 本项目代码采用 [MIT 协议](LICENSE)。
- 第三方组件与数据的版权及许可声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)，分发安装包时请一并保留。
