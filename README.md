<p align="center">
  <img src="icon.png" width="112" alt="ClassIsland.BirthdayPlus icon" />
</p>

<h1 align="center">ClassIsland.BirthdayPlus</h1>

<p align="center">
  支持 AI 生成专属「属性面板」签文、带有轻量级蛋糕雨特效的班级生日提醒组件。
</p>

<p align="center">
  <a href="https://github.com/MuttonIsHere/ClassIsland.BirthdayPlus/releases"><img alt="Release" src="https://img.shields.io/github/v/release/MuttonIsHere/ClassIsland.BirthdayPlus?label=release"></a>
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-yellow.svg"></a>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 8" src="https://img.shields.io/badge/.NET-8.0-512BD4"></a>
  <a href="https://classisland.tech/"><img alt="ClassIsland" src="https://img.shields.io/badge/ClassIsland-2.1.0.1-6C5CE7"></a>
</p>

> **Credits first.** 本项目站在 ClassIsland 社区的肩膀上：感谢 ClassIsland 提供强大的插件 SDK，也感谢
> `PikaBoo0.birthdayisland` 等社区先行者提供的生日插件构思。
> 完整致谢见文末 [灵感来源与致谢 (Credits)](#灵感来源与致谢-credits)。

---

## 简介

**ClassIsland.BirthdayPlus** 是 ClassIsland 2.1 的班级生日惊喜插件。

它每天只在老师设定的时间检查一次名单：如果当天有寿星，就调用云端大语言模型生成一段 30 字以内的
「赛博签文」——把同学的性格标签变成游戏属性加成；随后在主界面卡片上展示，并飘落 3–10 秒的轻量蛋糕雨。
没有寿星时安静待机，不读文件、不联网、不占 GPU。

项目为「教室一体机内存吃紧、学生无法带手机」的场景设计：不引入粒子引擎，不需要学生端，
所有数据留在本机，AI 只是锦上添花，失败会自动回退到本地祝福。

## 特性

- **每日定时，平时静默**：调度器 20 秒才比较一次时间；未到触发点不读名单、不调用 AI。
- **全渠道导入**：TXT / CSV 文件、剪贴板文本，兼容逗号、空格、制表符、分号、竖线，以及「姓名：生日」冒号写法。
- **表格可视化编辑**：设置页直接改姓名 / 生日 / 标签，支持新增、删除，修改后静默写回 JSON。
- **坏行不崩溃**：格式错误的行自动跳过，并提示「第 X 行格式错误」。
- **AI 专属签文**：兼容任意 OpenAI 风格的 `/chat/completions` 接口，默认限制 30 字。
- **接口防呆**：Base URL 已含 `/chat/completions` 时不会重复拼接；模型名自动 `Trim` + 小写。
- **全屏炸屏特效**：透明置顶全屏窗口 + 自绘 `DrawingContext`，中心冲击波 + 200 个粒子三波爆发，
  文字从高斯模糊到清晰地 Q 弹放大。
- **星座幸运色主题**：按寿星星座每天取一次幸运色，用径向渐变铺满大屏——中心是幸运色光晕，
  四周渐变为深色；颜色过暗自动调亮、过亮自动降低透明度，彻底告别死板纯黑。接口失败静默回退星座默认色。
- **农历生日**：名单里写「农历 2008-12-08」或 `"isLunar": true` 即按农历过生日；
  内置离线农历换算（1901–2100，不联网），闰月、腊月三十小月都处理；UI 显示「农历生日快乐」。
- **周末 / 假期补发**：记录最后运行日期，周一或假期结束第一次启动时回看错过的寿星，
  补放一次特效，文案为「周末错过的祝福：…」，多人时字号自动缩小。
- **赛博奇幻森林（v1.4.0）**：纯代码绘制的蝴蝶（翅膀正弦扇动、贝塞尔路径飞入、绕文字盘旋）、
  左右彩带礼花炮、每秒升空的火箭烟花、文字出场震屏、星座幸运色霓虹流光边框、背景星座连线。
- **三种特效模式**：全屏炸屏 / 轻量蛋糕雨 / 关闭所有特效；页面顶部「启用生日特效」总开关，上课一键静音。
- **轻量蛋糕雨**：透明置顶 Avalonia 窗口 + Canvas，固定 24 个 Emoji `TextBlock`，30/60/120fps 可选，结束即销毁。
- **两种名单格式**：`birthday.json` / `birthday.csv`，支持姓名、生日月日、性格标签。
- **失败静默回退**：AI 未配置、超时、断网、限流、Key 错误，一律显示本地兜底祝福，不弹红错、不卡宿主。
- **手动预览**：点击主界面卡片，或在设置页点「立即预览」，即可测试 AI 与蛋糕雨。
- **新手欢迎向导**：首次启动自动弹三步向导（导入名单 → 配置 AI → 设置时间），上手零门槛。
- **一键复用 AI 配置**：可从 QQ 调课同步插件、AIIsland 本机配置一键导入接口 / Key / 模型。
- **完整生日 + 自动年龄**：支持 `YYYY-MM-DD`，自动算实足年龄（今年生日未到减 1，兼容 2/29 闰年边界），AI 与卡片都会带上年龄。
- **赛博许愿池（v1.5.0）**：每位同学多了专属色、个性签名、担 / 偶像、未来寄语四项资料，
  卡片与全屏特效用小字把它们优雅地排在 AI 签文下面（单人三行、多人带名字）。
- **专属色覆盖幸运色**：填了 `customColor` 就完全跳过每日星座接口，渐变底、粒子、冲击波、霓虹边框
  全部换成这个颜色；只对过暗/过亮做最低可读性校正，色相不动。没填才走星座幸运色。
- **详细编辑弹窗**：表格行不再塞一堆输入框，点「详细编辑」在弹窗里填姓名、生日、标签、签名、担、寄语，
  专属色带 12 色预设板 + Hex 输入 + 实时预览；取消不会改动任何数据。
- **AI 彻底懂梗**：提示词把姓名、年龄、爱好、担、签名、寄语一起交给模型，
  生成「极具网感、幽默且热血」的专属生日属性面板（仍限制 30 字，保证大屏一行显示）。
- **推理模型友好**：`max_tokens` 默认 1024，正文为空时先从思考内容挖答案、必要时自动重试一次。
- **帧率可调 + 智能降级**：蛋糕雨 30 / 60 / 120fps 可选，可用内存吃紧时自动降频或跳过特效。
- **设置页三组折叠**：名单与时间 / AI 模型 / 特效与开关，用 Expander 归类，不再散落一屏。
- **设置页防呆**：触发时间选择器、特效开关、3–10 秒时长滑块、AI 超时、测试与导入按钮。

## 兼容性

| 项目 | 版本 |
| --- | --- |
| ClassIsland | 2.1.0.1（推荐） |
| 插件 SDK | `ClassIsland.PluginSdk` **2.1.0.1** |
| 运行时 | .NET 8 / `net8.0` |
| 系统 | Windows 10 / 11（ClassIsland 宿主平台） |

> 本项目使用 `ClassIsland.PluginSdk` 2.1.0.1 构建。SDK 及其依赖归 ClassIsland 作者所有，
> 遵循其各自的开源许可证（SDK 为 LGPL-3.0-only）。

## 安装

### 方式一：Release 安装包（推荐）

1. 打开 [Releases](https://github.com/MuttonIsHere/ClassIsland.BirthdayPlus/releases)，下载
   最新的 `BirthdayPlus-*.cipx`。
2. 打开 ClassIsland → 设置 → 插件，选择「从本地安装」，选中该 `.cipx`。
3. 重启 ClassIsland。

### 方式二：手动部署

把插件目录整个复制到 ClassIsland 的插件目录：

```text
<ClassIsland 根目录>/data/Plugins/mutton.birthdayplus/
├── BirthdayPlus.dll
├── BirthdayPlus.deps.json
├── BirthdayPlus.runtimeconfig.json
├── manifest.yml
├── icon.png
└── README.md
```

重启 ClassIsland。插件配置与名单会生成在：

```text
<ClassIsland 根目录>/data/Config/Plugins/mutton.birthdayplus/
├── settings.json      # 本机配置（含 AI Key，不要提交）
├── birthday.json      # 班级名单（不要提交真实数据）
├── state-cache.json   # 当日结果缓存
└── logs/              # 插件日志
```

确认加载：ClassIsland 日志出现 `生日惊喜 BirthdayPlus(mutton.birthdayplus,1.5.0.0)`；
插件日志在 `data/Config/Plugins/mutton.birthdayplus/logs/birthdayplus-yyyyMMdd.log`。

### 添加组件

主界面 → 右键 → 组件 → 添加「生日惊喜」。

> 组件不会自动出现，需要手动添加一次。设置页的「立即预览」不需要添加组件也能看特效。

## 快速开始

**最简单**：首次安装后，欢迎向导会自动弹出「导入名单 → 配置 AI → 设置时间」三步，跟着走完即可。

手动方式：

1. 打开 设置 → 插件 → 生日惊喜。
2. 设置「每天触发时间」（默认 `08:00`）与「启动补查」。
3. 用真实名单替换 `birthday.json`，或直接在设置页导入 TXT / CSV / 剪贴板（见下一节）。
4. 在表格里检查姓名、生日、标签；修改会自动保存。
5. 点击「立即预览」检查 AI 文案与蛋糕雨；确认无误后保存设置。

## 数据源格式

插件默认读取 `<配置目录>/birthday.json`，也支持 `birthday.csv`。文件名可在设置页修改。
首次安装且文件不存在时，插件会自动生成一份带「今天」日期的示例名单，方便装完立即看到效果。
请把示例替换成真实名单。

### JSON（推荐）

```json
{
  "students": [
    {
      "name": "张三",
      "birthday": "11-27",
      "tags": ["喜欢打篮球", "数学课代表"],
      "signature": "不努力就去搬砖",
      "idol": "周杰伦",
      "futureMessage": "希望考上理想高中",
      "customColor": "#FF6B9D"
    },
    {
      "name": "李四",
      "birthday": "03-15",
      "tags": "画画很厉害、经常迟到"
    },
    {
      "name": "王五",
      "birthday": "12-08",
      "isLunar": true,
      "birthDate": "2008-12-08",
      "tags": ["农历生日"]
    }
  ]
}
```

- 根节点可以是数组，也可以是 `{ "students": [...] }`（兼容 `"名单"` 键）。
- `name` / `姓名` / `名字` 均可作为姓名字段。
- `birthday` 支持 `11-27`、`11/27`、`11月27日`、`1999-11-27`、`1999/11/27`、`1127`、`19991127`。
- 含年份时同时写入 `birthDate`（`yyyy-MM-dd`），用于自动计算年龄；只有 `MM-DD` 时省略 `birthDate`，保持「只祝福、不显示年龄」。
- `isLunar`（或 `农历`）为 `true` 时，`birthday` 的月日按**农历**理解；也可以直接在生日字符串前写「农历」。
- 农历生日的 `birthDate` 存的是**农历**出生年月日，用于计算实足年龄；只有月日时同样不显示年龄。
- `tags` 可以是数组，也可以是字符串；分隔符支持 `、` `,` `，` `;` `；` `/` `|` 和空格。
- 同名学生会按「姓名 + 生日 + 历法」去重。
- `signature`（签名）/ `idol`（担、偶像）/ `futureMessage`（未来寄语）为 v1.5.0 新增的个性资料，
  会出现在主界面卡片、全屏特效小字和 AI 提示词里；中文键名 `签名` / `担` / `寄语` 同样可识别。
- `customColor` 是同学专属色，只接受 Hex（`#RGB` / `#RRGGBB` / `#AARRGGBB`，可省略 `#`）。
  **填了就不请求每日幸运色接口**，全屏特效的渐变背景、粒子、冲击波全部换成这个颜色；
  留空才走星座幸运色。

### CSV

```csv
姓名,生日,性格标签
张三,11-27,喜欢打篮球、数学课代表
李四,03-15,画画很厉害、经常迟到
```

- 使用 UTF-8 编码（带不带 BOM 均可）。
- 表头支持 `姓名/名字/name`、`生日/出生日期/birthday/birth`、`标签/性格标签/tags/tag`。
- 农历生日在生日列前加「农历」：`王五,农历 12-08,喜欢下棋`；TXT / 剪贴板导入同样适用。
- 没有表头时按「姓名, 生日, 标签」三列解析；也支持 Tab 分隔。
- 以 `#` 开头的行会被忽略，方便写注释。

### TXT / 剪贴板导入（v1.1.0）

设置页支持「导入 TXT / CSV」和「从剪贴板导入」。从微信聊天记录、Excel 复制出来的文本可以直接粘贴。

每行一位同学，分隔符支持半角 / 全角逗号、空格、制表符、分号、竖线：

```text
张三, 11-27, 学霸, 爱睡觉
李四 03-15 画画很厉害 经常迟到
王五	11月27日	数学课代表
11-27,赵六,篮球,数学
```

规则：

- 姓名可以在前，也可以在生日后面；解析器会寻找第一个可识别的生日。
- 生日之后的字段都会当作标签，支持 `、` `,` `，` `/` `|` 继续拆分。
- 表头（`姓名,生日,性格标签` / `name,birthday,tags`）、空行、`#` / `//` 注释会自动跳过。
- CSV 双引号字段支持 `""` 转义，例如 `"张三","11-27","篮球,数学"`。
- 格式不对的行不会中断导入，会跳过并在下方列出「第 X 行格式错误：原因」。
- 导入时可选「合并到现有名单」；不勾选则用导入内容替换原名单。
- 导入或编辑后统一写回 `birthday.json`；如果之前把文件名设成 `.csv`，会自动切回 `birthday.json`，保证组件读到最新数据。

> 解析只用 `StreamReader.ReadLine` 逐行读取 + 手写正则 / `string.Split`，不引入 EPPlus 等 Excel 解析库。
> 坏行只记录行号，不抛异常；大文件也不会一次性全部读进内存。

> **隐私提醒**：`birthday.json` / `birthday.csv` 已加入 `.gitignore`。请勿把真实学生姓名、
> 生日、性格标签提交到 Git 仓库、Issue 或公开演示中。仓库只保留 `birthday.sample.json` 模板。

## AI 接口配置

插件调用任意 OpenAI 兼容的 `POST {Base URL}/chat/completions` 接口。

| 配置项 | 说明 |
| --- | --- |
| 启用 AI | 关闭后直接使用本地兜底文案，不发起网络请求 |
| 服务商预设 | DeepSeek、智谱 GLM、Kimi、通义千问、豆包（火山方舟）、OpenAI、硅基流动、OpenRouter、自定义 |
| Base URL | 例如 `https://api.deepseek.com/v1`；也可以直接填完整的 `.../chat/completions` |
| 模型名称 | 例如 `deepseek-chat`、`glm-4`、`qwen-plus`；发送前自动 `Trim`，不含 `/` 时转小写 |
| API Key | 只保存在本机 `settings.json`，不会写入日志 |
| 最大输出 tokens | 默认 1024，可调 0–8192；填 0 表示不传该参数；推理模型建议调大 |
| AI 超时 | 默认 8 秒，可调 3–20 秒 |
| 本地兜底祝福 | 支持 `{name}` 占位符；AI 失败时直接展示 |

### URL 与模型名防呆

- Base URL 可以填 `https://api.deepseek.com/v1`，也可以直接填智谱的完整地址
  `https://open.bigmodel.cn/api/paas/v4/chat/completions`。
- 拼接前会先 `TrimEnd('/')` 去掉末尾多余斜杠；如果路径已经以 `/chat/completions` 结尾，就直接使用，
  不会出现 `.../chat/completions/chat/completions`。
- 带 query / fragment 的地址会把 `/chat/completions` 插在它们前面。
- 模型名称发送前统一 `Trim()`；不含 `/` 时转小写（`GLM-4-Flash ` → `glm-4-flash`），
  含 `/` 的路由型 ID（如 SiliconFlow 的 `Qwen/Qwen2.5-7B-Instruct`、OpenRouter 的 `vendor/model`）保持原样只去空格。
- `temperature` 固定 `0.9`，同时落在 OpenAI 的 [0,2] 与智谱 GLM 的 [0,1] 合法区间；
  请求体只发送 `model` / `messages` / `temperature` / `max_tokens` / `stream` 五个标准字段。
- 失败时会把服务端 `error.message` 和请求 endpoint 写进日志，例如
  `请求参数被拒绝（HTTP 400）：temperature参数非法：限制数值范围[0,1]`，便于一眼定位。
- 保存设置时也会归一化 Base URL 与模型名，重新打开设置页看到的就是实际发送值。

### 从其他插件一键导入

首次启动时，如果本插件 Key 为空，会自动读取同级 QQ 调课同步插件的配置。也可以手动一键导入：

```text
data/Config/Plugins/qq.classsync/Settings.json                     # QQ 调课：读取 AiApiKey / AiBaseUrl / AiModel
data/Config/Plugins/ClassIsland.AISmartClass/aisettings.json      # AIIsland：读取 endpoint / apiKey / model
```

设置页和欢迎向导里都有「从 QQ 调课插件导入」「从 AIIsland 导入配置」按钮，可手动一键复用。
AIIsland 的 `endpoint` 已是完整的 `.../chat/completions` 地址，导入后插件不会重复拼接。
导入过程只读本地文件、不联网，Key 不会写进日志。

### 生成规则与回退

- 输入：学生姓名 + 性格标签 + 当天日期。
- 输出：30 个字符以内的中文祝福，必须以「姓名生日快乐！」开头，并带 1–2 个夸张的属性加成。
- 清洗：去掉引号、换行、Markdown 标记；如果模型漏掉姓名，会自动补上；超长按文本元素截断。
- 回退：任何异常（未配置、超时、断网、401/403/404/429、返回为空）都静默使用本地文案。

示例输出：

```text
示例同学生日快乐！篮球命中率+50%，数学题护甲+100%
```

## 设置项

| 设置 | 默认值 | 说明 |
| --- | --- | --- |
| 启用生日惊喜 | 开 | 关闭后不检查名单，组件也隐藏 |
| 每天触发时间 | `08:00` | 24 小时制 `HH:mm`；到点才读名单、调 AI |
| 启动补查 | 开 | 宿主启动时如果已过触发时间，补查一次（只补一次） |
| 今日无寿星时隐藏 | 关 | 默认显示「今日无生日」，方便点击预览 |
| 名单文件名 | `birthday.json` | 相对插件配置目录，支持 `.json` / `.csv`；导入/编辑后统一写回 JSON |
| 导入 TXT / CSV | — | 文件选择器，逐行流式读取，坏行提示行号 |
| 从剪贴板导入 | — | 直接粘贴微信 / Excel 文本，按同一套容错规则解析 |
| 导入时合并 | 关 | 勾选则合并到现有名单，不勾选则替换 |
| 名单表格 | — | 直接编辑姓名 / 生日（YYYY-MM-DD 或 MM-DD）/ 标签；新增、删除；自动保存 |
| 详细编辑弹窗 | — | 表格行点「详细编辑」：姓名、生日、标签、签名、担 / 偶像、未来寄语、专属色；保存后立即落盘 |
| 专属色 | 空 | 单人 Hex 色值（如 `#FF6B9D`）；填了直接覆盖星座幸运色并跳过接口；留空跟随幸运色 |
| 最大输出 tokens | 1024 | 0–8192；填 0 = 不传；推理模型建议调大 |
| AI 超时 | 8 秒 | 3–20 秒 |
| 启用生日特效（总开关） | 开 | 关闭后任何模式都不播放，只显示文字卡片；上课一键静音 |
| 特效模式 | 全屏炸屏 | 全屏炸屏 / 轻量蛋糕雨 / 关闭所有特效 |
| 全屏炸屏时长 | 8 秒 | 5 / 8 / 10 秒三档 |
| 全屏文字字体 | 微软雅黑 | 微软雅黑 / 宋体 / 黑体 / 自定义字体名 |
| 补发周末 / 假期生日 | 开 | 启动时回看上次运行之后最多 14 天的寿星，补放一次特效；首次安装无记录时不补发 |
| 星座幸运色背景 | 开 | 按寿星星座取幸运色做全屏径向渐变；同一天同一星座只请求一次并本地缓存；失败回退星座默认色 |
| 蛋糕雨帧率 | 60 fps | 30 / 60 / 120 三档，默认 60 |
| 智能降级 | 开 | 播放前检测可用内存：< 300MB 跳过所有特效；300–500MB 炸屏降级为蛋糕雨（30fps） |
| 蛋糕雨持续时间 | 5 秒 | 3–10 秒滑块 |
| 欢迎向导 | 首次启动弹一次 | 三步：导入名单 → 配置 AI → 设置时间；完成或跳过后不再自动弹，设置页可手动重开 |

## 性能设计

项目刻意把性能红线写进实现，而不是靠“应该不卡”：

- **调度**：`PeriodicTimer` 每 20 秒只做一次时间比较；未到触发点不读文件、不联网。
- **全屏炸屏**：自绘 `DrawingContext`，粒子固定 200 个、数组预分配；画笔按 6 色 × 8 档亮度预创建，逐帧零分配；60fps 驱动，5/8/10 秒后停表、清空粒子、关窗。
- **蛋糕雨**：固定 24 个 `TextBlock`，每个只有一个 `TranslateTransform`；`DispatcherTimer` 按 30/60/120fps 驱动。
- **收场**：到时立即 `Stop()` → 停表、退订事件、`Canvas.Children.Clear()`、`window.Content = null`、
  `window.Close()`，并丢弃全部元素引用。
- **名单解析**：`StreamReader.ReadLine` 逐行读取，手写正则 / `string.Split`；不一次性加载大文件，不引用 Excel 解析库。
- **无重型依赖**：不引入粒子引擎、不写 GPU 着色器、不加第三方渲染库。
- **帧率可调**：蛋糕雨 `DispatcherTimer` 间隔按 30 / 60 / 120fps 切换（默认 60fps），逐帧用真实 `elapsed` 计算位移，改帧率不影响下落速度。
- **智能降级**：每次播放前用 `GlobalMemoryStatusEx` 读系统可用物理内存；低于 300MB 跳过所有特效，300–500MB 把全屏炸屏降级为轻量蛋糕雨（30fps）；读不到时不判断。
- **AI**：串行调用 + 超时；失败只写本地日志，不阻塞 UI 线程。
- **缓存**：当日结果写入 `state-cache.json`，宿主重启不会重复烧 token。

## 构建

需要 .NET 8 SDK：

```bash
dotnet restore
dotnet build -c Release
```

产物：

```text
bin/Release/net8.0/BirthdayPlus.dll
```

手动打 `.cipx`（本质是 zip）：

```bash
cd bin/Release/net8.0
zip -9 ../../../dist/BirthdayPlus-1.5.0.cipx \
  BirthdayPlus.dll BirthdayPlus.pdb BirthdayPlus.deps.json \
  BirthdayPlus.runtimeconfig.json manifest.yml icon.png README.md birthday.sample.json
```

仓库内置 `.github/workflows/release.yml`：推送 `v*` tag 时，GitHub Actions 会自动构建并创建
Release、按 tag 生成 `BirthdayPlus-<version>.cipx`。也可以在 Actions 页面手动触发。

## 目录结构

```text
BirthdayPlus/
├── Components/          # 主界面生日卡片
├── Effects/             # 全屏炸屏（星座幸运色主题）+ 轻量蛋糕雨
├── Models/              # 名单、祝福、快照模型
├── Services/            # 名单读取、容错导入解析、AI 导入器、调度、状态、日志、首启向导服务
├── Settings/            # 配置模型、设置页、欢迎向导窗口
├── tools/               # 图标生成脚本
├── birthday.sample.json # 名单模板（唯一允许提交的名单文件）
├── manifest.yml         # 插件清单
├── icon.png
├── BirthdayPlus.csproj
├── README.md
├── LICENSE
└── .github/workflows/release.yml
```

## 隐私说明

- 名单、配置、缓存、日志全部保存在本机 ClassIsland 配置目录。
- 只有启用 AI 且当天有寿星时，才会把「姓名 + 性格标签 + 日期」发送给你配置的 AI 服务商。
- 不包含任何遥测、统计或远程上报。
- 仓库与 Issue 中请不要提交真实学生个人信息。

## 贡献

欢迎 Issue 和 Pull Request。提交前请：

1. 确保 `dotnet build -c Release` 为 0 warning / 0 error；
2. 不要提交 `bin/`、`obj/`、`dist/`、`*.cipx`、`settings.json`、真实 `birthday.json`；
3. 不要在学生数据、截图或日志中暴露真实姓名与生日。

## 更新日志

### v1.5.0

赛博许愿池：把「生日祝福」升级成「每个同学的专属属性面板」。

- **名单模型新增四字段**：`customColor`（专属色）、`signature`（签名）、`idol`（担 / 偶像）、
  `futureMessage`（未来寄语）；JSON / 读盘 / 保存 / 缓存全链路保留，旧名单文件完全兼容。
- **专属色覆盖机制**：命中 `customColor` 时**不请求**每日星座幸运色接口，渐变背景、粒子调色板、
  冲击波、霓虹边框、文字高光全部改用该色；只做过暗提亮 / 过亮压暗的最低可读性校正，色相不变。
  该优先级独立于「星座幸运色背景」开关 —— 同学亲自指定的颜色不会被总开关悄悄关掉。
- **设置页大改造**：表格行原来的「删除」旁新增「详细编辑」，姓名 / 生日 / 标签仍可直接改；
  签名、担、寄语、专属色收进弹窗（12 色预设板 + Hex 输入 + 实时预览 + 一键清除），
  点「取消」原数据一字不动。
- **卡片与全屏特效小字**：AI 签文下方展示「签名 · 担 · 寄语」，单人三项各一行、多人前面带名字；
  全屏小字延迟 0.45 秒淡入，不跟主文案一起砸出来；卡片底色、边框、小字跟随专属色。
- **AI 提示词升级**：把姓名、年龄、性格标签、担、签名、未来寄语一并交给模型，生成
  「极具网感、幽默且热血」的专属生日属性面板；未填项明确标注「（未填写）」，不让模型编造。
- 修复：`Load()` 的第二层投影曾只保留部分字段（v1.3.0 丢 `IsLunar` 的同一个位置），
  本次已补全新字段，并补了 68 项断言覆盖 Hex 规范化、专属色优先级、JSON 往返、旧数据兼容与提示词注入。

### v1.4.0

- **蝴蝶（纯代码绘制）**：`StreamGeometry` 画对称翅膀 + 身体，不引入任何 GIF / 图片；
  颜色取寿星星座幸运色，带外发光。
- **蝴蝶飞行**：16 只（8 只从四周飞入 + 8 只绕文字盘旋）；飞入组预计算 5 秒 × 60fps 的路径点，
  逐帧只做索引查表；翅膀用 `ScaleTransform` 按 `Math.Sin` 高频缩放。
- **彩带礼花炮**：左右下角向屏幕中心斜上方喷射细长旋转彩带，分两批（开场 + 2.3 秒）覆盖全程。
- **升空火箭**：每 1 秒从屏幕底部随机位置升起，到中上方自动爆成 11 颗环形星光。
- **震屏**：文字出场 0.5 秒内，整个自绘层用矩阵平移做高频抖动，不改窗口位置、不触发布局重排。
- **霓虹流光边框**：四边使用星座幸运色发光描边，流光沿屏幕周长匀速移动。
- **星座连线**：背景 48 颗闪烁星点 + 4 组星座简笔画（北斗 / 猎户 / 仙后 / 天鹅），细线连成图案。
- **性能**：粒子池固定 186 个（中心 84 + 彩带 36 + 星光 66，硬上限 300），全部预分配复用；
  实测 1920×1200 稳定 60fps+；可用内存 < 500MB 时自动砍掉蝴蝶 / 彩带 / 火箭，只留文字与中心粒子。

### v1.3.1

- **卡死根因（真实宿主复现）**：每次点「新增同学」都调用 `ListBox.ScrollIntoView`，
  `BringIntoView` 冒泡到设置页外层 `ScrollViewer`，触发整页重新测量/排布。
  在复刻 `ScrollViewer → StackPanel → Expander → StackPanel → Border → ListBox` 的测试里，
  200 次新增耗时 **19,171 ms**；去掉 `ScrollIntoView` 后降到 **667 ms**（约 110ms/次 → 3.3ms/次）。
- **去掉新增后的自动滚动**：新行追加在列表末尾，由用户自己滚动；不再让列表滚动绑架整页。
- **固定列表高度**：`ListBox.Height = 360`（不再只给 `MaxHeight`），测量阶段必定拿到有限高度，
  `VirtualizingStackPanel` 不会退化为全量实现。
- **统计防抖**：新增/连续编辑只做 O(1) 提示，完整统计（含农历换算）合并到 300ms 后执行。
- **诊断日志**：新增时按第 1/2/3/5/10/20 次（之后每 50 次）输出
  `[名单诊断] 数据 N 条｜已实现容器 M 个｜ListBox 宽x高`；日志是同步文件写入，故做了节流。
- **虚拟化改造（保留）**：`ListBox + VirtualizingStackPanel + 可回收模板`、`ObservableCollection`、
  `INotifyPropertyChanged`、列表级统一事件、失焦 / 删除 / 保存按钮按需落盘。
  100 位同学只创建约 11 套行控件。

### v1.3.0

- **农历生日**：`birthday.json` 支持 `"isLunar": true`，TXT / CSV / 剪贴板支持「农历 2008-12-08」「阴历12-08」
  等写法；设置页表格显示为「农历 2008-12-08」，可直接编辑。
- **离线农历换算**：基于 .NET 内置 `ChineseLunisolarCalendar`（1901–2100），不联网、不引第三方库；
  闰月自动跳过（闰四月出生按四月过），腊月三十遇到只有 29 天的小月按廿九过。
- **农历匹配与年龄**：每天把农历生日换算成今年公历再判断；年龄按农历年计算，今年生日未到自动减 1。
- **文案区分**：全员农历显示「农历生日快乐」；公历农历混合时，农历同学名字后加「·农历」。
- **周末 / 假期补发**：新增 `LastRunDate` 记录最后一次检查日期；周一或假期结束启动时，
  回看上次运行之后、今天之前（最多 14 天）的寿星，补放一次特效。
- **补发文案**：「周末错过的祝福：祝张三、李四同学生日快乐！」；多人时长文案字号自动缩小（56 → 48 → 40 → 34）。
- **设置页新增**：「补发周末 / 假期错过的生日」开关，默认开启；首次安装没有历史记录时不补发。
- 补发状态写入 `state-cache.json`，宿主重启后仍保持「补发模式」文案。

### v1.2.5

- **星座幸运色背景**：按寿星生日自动判定星座（分界日期精确到日，如双子座 5/21–6/21，跨年 1/1–1/19 归摩羯），
  从免费运势接口取当日幸运色，作为全屏径向渐变的中心色，四周渐变为深色——大屏不再是死板的纯黑。
- **中文颜色名映射**：内置 100+ 条精确色名（草根白 / 玉石白 / 梅子青 / 嫩芽绿 / 金杏橙 / 宝石蓝 / 浅莲红 …），
  并支持「去『色』后缀」「关键词兜底」「#RRGGBB 直读」三级匹配；无法识别的色名回退该星座默认色。
- **亮度自适应**：颜色过暗自动向白调亮（保留色相），过亮则降低中心光晕透明度，保证白字与描边始终清晰。
- **一天一次缓存**：同一天同一星座只请求接口一次，结果写入内存 + `zodiac-color-cache.json`，
  宿主重启也不重复请求；接口超时 / 限流 / 返回异常时静默回退，绝不阻塞祝福上屏。
- **粒子与文字跟随主题**：粒子调色板改为「主题高光 / 主题色 / 提亮色 / 两个邻近色 / 白核」，
  冲击波、中心闪光、文字渐变与发光全部使用同一主题色系，整屏观感统一。
- **设置页新增开关**：「按寿星星座使用幸运色作为全屏背景主题」，可随时关闭回到默认金色。
- 幸运色请求与 AI 生成并行，正常网络下播放不会额外等待。
- **记事本友好导入**：支持「张三：2012/08/15」「李四: 08-15」「王五：12/08/15：学霸」这类手写格式；
  中英文冒号均可，姓名可在前或后，冒号后的剩余段自动按标签切分。
- **斜杠日期与两位年份**：识别 `YYYY/MM/DD`、`MM/DD`，并把 `YY/MM/DD` 的两位年份自动补全
  （`12/08/15` → 2012-08-15，`95/08/15` → 1995-08-15；若补 20 会落到未来则补 19）；
  Excel 导出的 `MM/DD/YY` 也能回退识别。

### v1.2.4

- **全屏炸屏特效**：透明置顶全屏窗口 + 自绘 `DrawingContext`，中心高光冲击波、200+ 粒子三波爆发、拖尾渲染，大屏底层暗化 95%。
- **字体自定义**：全屏文字支持微软雅黑（默认）/ 宋体 / 黑体 / 自定义字体名，设置页下拉选择。
- **文字包装**：8 方向粗描边 + 白→浅金渐变 + 金色发光阴影，任何背景色下都清晰饱满；出场为「砸出」放大 + 短促震动 + 模糊对焦。
- **全屏定位修复**：暗化与粒子改为同一自绘层，彻底解决高 DPI / 多屏下「只铺满半屏、挤到右边」的问题；文字与爆发中心严格位于屏幕正中心。
- **三种特效模式**：全屏炸屏 / 轻量蛋糕雨 / 关闭所有特效，设置页下拉切换；页面顶部新增「启用生日特效」总开关，上课一键静音。
- **炸屏时长可选**：5 / 8 / 10 秒，到时立即清空粒子、关闭窗口并释放引用。
- 新增「性能吃紧时自动降级 / 关闭特效」开关，默认开启。
- 每次播放前检测系统可用物理内存：低于 300MB 跳过所有特效、只显示祝福文字；300–500MB 把全屏炸屏降级为轻量蛋糕雨（30fps）。
- 旧版配置（无 `EffectMode` 字段）自动迁移：原来开蛋糕雨就保持蛋糕雨，原来关掉就保持关闭，升级不突袭。

### v1.2.3

- 蛋糕雨帧率可配置：30 / 60 / 120 fps 三档，默认 60fps。
- 每次播放前检测系统可用物理内存：低于 300MB 直接跳过蛋糕雨、只显示祝福文字；300–600MB 自动降到 30fps。
- 内存读取失败或非 Windows 时不降级，保持用户选择的帧率。
- 支持完整出生年月日：`YYYY-MM-DD` / `YYYY/MM/DD` / `1999年11月27日`，自动计算实足年龄（今年生日未到自动减 1，兼容 2/29 闰年边界）。
- 只有 `MM-DD` 的旧数据完全兼容，保持「只祝福、不显示年龄」。
- 年龄会传给 AI（Prompt 追加「今天是某某的 X 岁生日，请结合年龄生成签文」），组件卡片显示「祝张三同学（17岁）生日快乐！」。
- 设置页生日列改为「生日 (YYYY-MM-DD 或 MM-DD)」，TXT / CSV / 剪贴板导入均支持带年份日期。

### v1.2.2

- 修复推理模型截断：`max_tokens` 默认从 120 提高到 **1024**；正文为空时先从 `reasoning_content` 里正则提取「姓名生日快乐！」答案，提取不到则自动重试一次（max_tokens 翻倍、追加「只输出最终答案」system 提示）。
- 设置页新增「最大输出 tokens（max_tokens）」：0–8192 可调，默认 1024，填 0 表示不传该参数。旁边注明「如果使用推理模型，建议调大此值」。
- 设置页改用 Expander 三组折叠：①名单与时间配置 ②AI 模型配置 ③特效与开关；保存与状态固定在底部。
- 欢迎向导排版优化：窗口加宽到 720×620，内容居中、边距与行距加大，不再挤在一起。
- 替换插件图标为全新的双层生日蛋糕（奶油花边 + 蜡烛光晕 + 彩色糖粒），设置页与向导标题加 🎂。

### v1.2.1

- 修复接智谱 GLM 必定 HTTP 400 的问题：`temperature` 从 1.15 改为 0.9，落在智谱 [0,1] 与 OpenAI [0,2] 的交集内。
- 请求体回归最标准的 OpenAI Chat Completions 格式：只发送 `model` / `messages` / `temperature` / `max_tokens` / `stream`。
- 错误信息增强：失败时附带服务端 `error.message`（如「temperature参数非法：限制数值范围[0,1]」）与请求 endpoint。
- 推理模型兼容：正文为空但只返回 `reasoning_content` 时，提示换用非推理模型或提高 `max_tokens`。

### v1.2.0

- 新增三步欢迎向导：首次启动自动弹「导入名单 → 配置 AI → 设置时间」，完成或跳过后不再自动弹；设置页可手动重开。
- 新增一键适配 AIIsland：自动读取 `ClassIsland.AISmartClass/aisettings.json` 的 `endpoint` / `apiKey` / `model`，设置页与向导均可一键导入。
- 模型名归一升级：含 `/` 的路由型 ID（SiliconFlow / OpenRouter 的 `vendor/model`）保持原样只去空格，其余强制小写，避免误伤大小写敏感的服务商。
- AIIsland 的完整 `.../chat/completions` 接口地址导入后不会重复拼接（复用 v1.1.1 的 URL 防呆）。

### v1.1.1

- Base URL 智能拼接：已包含 `/chat/completions` 时直接使用，不再重复追加。
- 拼接前 `TrimEnd('/')` 清理末尾多余斜杠；带 query / fragment 的地址也能正确插入后缀。
- 模型名称发送前自动 `Trim()` + 转小写，例如 `GLM-4-Flash` → `glm-4-flash`。
- 保存设置时同步归一化 Base URL 与模型名，避免设置页显示与实际请求不一致。

### v1.1.0

- 新增 TXT / CSV 文件导入：逗号、空格、制表符、分号、竖线均可作为分隔符。
- 新增「从剪贴板导入」，支持微信 / Excel 文本直接粘贴。
- 新增可视化名单表格：直接编辑姓名、生日、标签，支持新增、删除。
- 新增导入容错：坏行跳过并提示「第 X 行格式错误」，不会崩溃或清空原名单。
- 新增「合并 / 替换」导入模式。
- 导入与编辑统一静默写回 `birthday.json`，并立即刷新组件状态与当日缓存。
- 解析器使用 `StreamReader.ReadLine` 逐行读取，不引入任何 Excel 解析库。

### v1.0.0

- 首个版本：每日定时、AI 赛博签文、轻量蛋糕雨、JSON / CSV 名单、设置页防呆。

## 灵感来源与致谢 (Credits)

### 中文

**致敬 ClassIsland。** 感谢 ClassIsland 提供了极其强大的插件 SDK，让我们能自由定制教室大屏，
把一个个小想法变成真正能在教室里跑起来的组件。

**致敬社区先驱。** 本项目的灵感来源于 ClassIsland 社区现有的生日插件（例如
`PikaBoo0.birthdayisland`）。感谢原作者提供了最初的构思与交互范式，让后来者不必从零开始。

**本项目诞生的初衷。** 在“教室一体机内存吃紧”和“学生无法带手机”的严苛物理条件下，
我们希望结合云端大语言模型（LLM），为同学们提供一种极具互动感、极低性能负担的专属庆生仪式。
它不追求华丽的粒子特效，而是把有限的资源用在“被记住”这件事上。

### English

**Standing on the shoulders of ClassIsland.** Huge thanks to ClassIsland for providing an
extremely capable plugin SDK that lets us customize the classroom display freely and turn small
ideas into components that actually run in a real classroom.

**Credits to the community pioneers.** This project was inspired by existing birthday plugins in
the ClassIsland community, notably `PikaBoo0.birthdayisland`. We thank the original author for the
initial concept and interaction model, so newcomers do not have to start from a blank page.

**Why this project exists.** In the harsh physical constraints of a classroom all-in-one with tight
memory and students who cannot bring phones, we wanted to combine a cloud LLM with a lightweight
on-screen ritual: an interactive, low-overhead way to make every student feel remembered. It is not
about flashy particle effects; it is about spending limited resources on the feeling of being seen.

## License

本项目代码以 [MIT License](LICENSE) 发布。

`ClassIsland.PluginSdk`、`ClassIsland.Core` 及其依赖归 ClassIsland 作者所有，遵循其各自的许可证
（SDK 为 LGPL-3.0-only）；本项目仅在运行时引用，不修改其源码。
