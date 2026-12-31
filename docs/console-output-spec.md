# RanaTextTool 控制台输出规范

> 状态：最终规范 1.4（2026-12-29），已由 v2.13.0 实施。  
> 1.4 修订：`fuck --status` 增加实际备份路径行，无论是否存在可用备份都显示。  
> 1.3 修订：正式启用 `[INFO]`／`[WARN]`，补充 `fuck` 的状态、预览、恢复行与完成汇总。  
> 1.2 修订：汇总失败标签改为完整 `[ERROR]`（与逐文件的 `[OK]`／`[ERR]` 区分）；原文首前缀去掉全角括号后再放入文末灰色方括号。  
> 1.1 修订：按追加要求把汇总行改为 `[SUCCESS] 完成：{完成状态}。[{原文首前缀}]` 格式（§4.7、§6.1 T5），其余规则不变。  
> 1.0 初版交付：代码分析 + 规则整理；后续按追加要求修订为 1.2 并在 v2.10.0 落地。  
> 参考：`../RanaPdfTool` 的控制台输出实现；基线：`docs/reference-design.md` §12、`README.md`。  
> 适用范围：`normalize`、`convert`、`fuck` 的状态行、错误行、汇总行，以及 `Program` 的异常与中断输出。Spectre 自动生成的 `--help`／`--version` 版式不在本规范内（通道仍见 §4.2）；unified diff 正文是独立的字节协议，只约束其不可被样式化，不改变其内容格式。

规范用语：**必须**（MUST）、**应当**（SHOULD）、**可以**（MAY）、**不得**（MUST NOT）。标为「预留」的条目当前没有调用点，启用前必须先补充本规范。

## 1. 结论速览

| 议题 | 规则 |
| --- | --- |
| 通道 | stdout 只放 unified diff 正文（以及框架渲染的 help／version）；所有状态、错误、汇总写 stderr。 |
| 行格式 | `[TAG]` + 一个半角空格 + 主体；另存结果写 `源 -> 目标`；说明放末尾全角括号。 |
| 标签词表 | 逐文件：`[OK]`、`[SAME]`、`[SKIP]`、`[DRY]`、`[DIFF]`、`[ERR]`；汇总专用：`[SUCCESS]`（无失败）／`[ERROR]`（失败 > 0）；说明与提醒：`[INFO]`、`[WARN]`。 |
| 错误 | 逐文件等错误统一用 `[ERR]`，取代 `错误：`；`[ERR] 主体：原因`，默认不打印堆栈；有失败的汇总行用完整的 `[ERROR]`。 |
| 颜色 | 只有 stderr 是交互终端时才着色；颜色只作语义增强，剥离 ANSI 后文本与规范逐字一致。 |
| 降级 | 重定向、`NO_COLOR`、`TERM=dumb`、不支持 ANSI 时一律纯文本。 |
| 汇总 | `[SUCCESS] 完成：{完成状态}。[{原文首前缀}]`（失败 > 0 时用 `[ERROR]`）：完成状态含四项计数与可选的 diff 报告信息，按语义着色；原文首前缀去括号后移到文末方括号内并灰显。 |
| 不做 | 不引入进度条、spinner、表格、时间戳、emoji、自动折行；不改 stdout diff 的字节。 |

## 2. 参考项目：RanaPdfTool 的输出格式

### 2.1 实现骨架

| 机制 | RanaPdfTool 的做法 | 证据 |
| --- | --- | --- |
| 专用错误控制台 | 另建一个 `IAnsiConsole`，`Out = new AnsiConsoleOutput(Console.Error)`；普通信息仍走默认 AnsiConsole（stdout）。 | `../RanaPdfTool/Utils/AnsiConsoleExtension.cs:10-24` |
| 自动降级 | `Ansi = AnsiSupport.Detect`、`ColorSystem = ColorSystemSupport.Detect`，由 Spectre 判断 ANSI／颜色能力。 | 同上 :11-16 |
| 状态标签 | `[INFO]` 灰、`[WARNING]` 黄、`[SUCCESS]` 绿、`[ERROR]` 红；标签在行首，后接一个空格和正文。 | `MergeCommand.cs:181,199,574,583`；`ResizeCommand.cs:115`；`ExtractCommand.cs:95` |
| 强调与路径 | 路径 `underline`，并包成 `[link=file:///...]` 的 OSC 8 超链接；数字用颜色加粗，关键词 `bold`。 | `MarkupHelper.cs:10-20`；`MergeCommand.cs:574`；`ResizeCommand.cs:115` |
| 进行中反馈 | 单个 `AnsiConsole.Progress()` 进度块：任务描述 + 进度条 + 百分比 + spinner + 耗时；`AutoClear(false)` 保留完成帧；进度条用处理中／完成两种强调色。 | `MergeCommand.cs:209-228`；`ResizeCommand.cs:39-70`；`ExtractCommand.cs:52-85` |
| 失败汇总 | `[ERROR] ... N errors.` → 可选的 critical 行 → 左对齐 `Rule` → 每条 `gray bold` 字段名 + 下划线上下文 + `WriteException(..., ShortenEverything)` + 空行。 | `MergeCommand.cs:583-592`；`ResizeCommand.cs:81-90` |
| 错误分级 | 预期业务异常只打一行友好消息；非预期异常打 `[ERROR] Unexpected Error Happened:` 后附异常与堆栈（`CliGuard.TryRun`；顶层异常处理器同理）。 | `CliGuard.cs:26-38,51-63`；`Program.cs:56-63` |
| 主题色 | Windows 读 DWM AccentColor 作为「处理中」色，默认黄；「完成」色默认绿；非 Windows 用默认值。 | `ColorHelper.cs:9-17` |

### 2.2 可复用的格式规律

1. **标签语法固定**：行首是方括号大写标签，后接一个空格和正文。标签即使去掉颜色也有完整语义。
2. **颜色只做语义提示**：红错误、黄警告、绿成功、灰信息；不整行铺色。
3. **成果物要可定位**：成功时指向输出路径，使用下划线和超链接（仅在交互终端）。
4. **失败必须收尾**：先给总数，再逐项给上下文与原始异常，且全部走错误通道。
5. **过程反馈成块**：进度信息整体呈现，完成后保留最终帧（`AutoClear(false)`）。
6. **错误分两类**：预期业务错误只给用户话术；非预期异常才给异常与堆栈。
7. **框架渲染**：帮助／版本由 Spectre 生成；命令描述是可读的完整句子。

### 2.3 采用与取舍

| 参考做法 | 是否采用 | 本项目的处理 |
| --- | --- | --- |
| 方括号标签 + 语义色 | 采用 | 沿用“标签 + 空格 + 正文”的语法；逐文件状态用本项目的 `[OK]` 等词表，汇总行按追加要求使用 `[SUCCESS]`／`[ERROR]`（见 §4.3、§4.7、附录 A）。 |
| ANSI／颜色自动检测 | 采用 | 另加 `NO_COLOR`、`TERM=dumb` 的显式降级（§4.5）。 |
| 成果物路径超链接 | 采用 | 仅对存在的结果文件／目录、仅交互终端；其余情况显示原始路径（§4.5）。 |
| 进度条／spinner | 不采用 | 本项目逐文件、一行一事件，输出必须能逐行捕获与断言；沿用当前顺序行模型，不加 live region。 |
| 失败 `Rule` + 异常堆栈 | 不采用默认呈现 | 逐文件用一行 `[ERR]` 并继续后续文件；堆栈默认不打印，避免批处理刷屏（§4.9）。 |
| 参考中成功／警告走默认控制台（stdout） | 不采用 | 本项目 stdout 已被 diff 独占，**一切人类文本走 stderr**（README「diff 与编码」已如此约定）。 |
| 预期／非预期错误分层 | 采用思想 | 两类都收敛为一行的 `[ERR]`；只有显式诊断模式才给堆栈。 |
| Windows 主题 AccentColor | 不采用 | 没有进度条，固定语义色即可，不读注册表。 |

## 3. 本项目现状

> §3 记录 v2.10.0 实施前的基线，保留用于对照与解释差异（T1–T5）；实现后的行为见 §4–§7、README 与 `docs/reference-design.md` §12。

### 3.1 输出通道

| 通道 | 现状内容 | 证据 |
| --- | --- | --- |
| stdout | unified diff 正文（原始 UTF-8、无 BOM、LF、无 ANSI）；`--version` 的干净版本号；`--help` 帮助。其余业务模式 stdout 为空。 | `Infrastructure/ConsoleReporter.cs:30-35`；`tests/RanaTextTool.Tests/CliIntegrationTests.cs:17,50-51,300-307` |
| stderr | 逐文件状态、文件错误、汇总、用法错误、未预期异常、中断行。 | `Services/Interfaces/IUserOutput.cs:3-12`；`ConsoleReporter.cs:24-28`；`Program.cs:79-113` |

`Program.cs:24-29` 把 `Console.OutputEncoding` 设为无 BOM 的 UTF-8；重定向环境下不允许设置时静默忽略。README 与设计文档约定：业务运行（normalize／convert）时 stdout 只写 diff 正文（框架生成的 help／version 是例外）。

### 3.2 输出入口与可注入点

- `IUserOutput` 只有四个方法：`Info`、`Error`、`Summary`、`WriteDiff`（`Services/Interfaces/IUserOutput.cs:4-12`）。
- `ConsoleReporter` 的 `Info`／`Error`／`Summary` 都是 `_error.WriteLine(message)`，**没有任何标签解析、颜色、转义或样式**；`WriteDiff` 直接向 stdout 写 UTF-8 字节（`Infrastructure/ConsoleReporter.cs:24-35`）。
- 构造函数可注入 `TextWriter error` 与 `Stream standardOutput`，测试用 `RecordingOutput` 记录三类文本和 diff（`tests/RanaTextTool.Tests/TestSupport.cs:69-87`）。这是后续加样式的最佳接缝。
- **旁路**：`Program.cs` 的异常处理器和中断分支直接 `Console.Error.WriteLine`（79、85、89、112-113），没有经过 `IUserOutput`。

### 3.3 现行逐文件模板（`Services/TextJobRunner.cs`）

| 事件 | 现行文本 | 位置 |
| --- | --- | --- |
| 另存成功 | `[OK] {src} -> {dst}` | :221 |
| 原地成功 | `[OK] {src}（已原地更新）` | :217 |
| 无变化 | `[SAME] {src}（内容无需改动）` | :162,298 |
| diff 无变化 | 同上（`RecordUnchanged`） | :139,146 |
| 疑似二进制跳过 | `[SKIP] {src}（疑似二进制文件）` | :125 |
| 另存目标已存在 | `[SKIP] {src} -> {dst}（目标已存在，使用 --force 覆盖）` | :180 |
| 缺读取权限跳过 | `[SKIP] {src}（当前用户无读取权限，已跳过；请放行读取权限后重试，或加 --force 临时授权）` | :288-290 |
| 缺写入权限跳过 | `[SKIP] {src}（当前用户无写入权限，无法原地替换，已跳过；请改用另存模式写入新文件，或加 --force 临时授权）` | :289-290 |
| dry-run 原地 | `[DRY] {src}（将原地更新）` | :196 |
| dry-run 另存 | `[DRY] {src} -> {dst}` | :200 |
| diff 有差异 | `[DIFF] {src}（将修改）` | :154 |
| 文件失败 | `[ERR] {src}: {message}`（**半角冒号**） | :305 |
| diff 报告已保存 | `[OK] diff 报告已保存：{report}` | :70 |
| diff 报告写入失败（文件） | `[ERR] 无法写入 diff 报告（{report}）：{message}` | :76 |
| diff 报告写入失败（stdout） | `[ERR] 无法写入 diff 报告（标准输出）：{message}` | :88 |

上述 `Info` 状态行都在 `!request.Quiet` 时输出；`Error` 行不受 `-q` 影响。

### 3.4 汇总行

`TextJobRunner.PrintSummary`（:316-339）只调用一次 `_output.Summary`，逐字模板为：

```text
[文首前缀]完成：更新 {U} 个，无变化 {N} 个，跳过 {S} 个，失败 {F} 个[；diff 报告：{report}]
```

| 模式 | 文首前缀 | 附加后缀 |
| --- | --- | --- |
| 普通（另存／原地） | 无 | 无 |
| `--diff` | `（diff 预览，未修改文本文件）` | 报告确实保存时：`；diff 报告：{report}` |
| `--dry-run` | `（预览模式，未写入文件）` | 无 |

`--diff` 优先于 `--dry-run`。计数含义：更新＝另存写出（内容相同也写）、原地替换、dry-run 计划写入、diff 有差异；无变化＝原地无差异或 diff 无差异；跳过＝疑似二进制、权限不足、另存目标已存在；失败＝逐文件失败与 diff 报告写入失败之和（`docs/reference-design.md` §12.1）。汇总永远打印，`-q` 也不例外。以上是 v2.10.0 之前的文本；本规范把汇总改为 §4.7 的新格式（迁移项 T5），原文首前缀的括号不再保留。

### 3.5 其它人类可读输出

| 情形 | 现行输出 | 通道 | 位置 |
| --- | --- | --- | --- |
| 用法／预检错误（退出码 2） | `错误：{message}` | stderr | `Commands/NormalizeCommand.cs:46`、`ConvertCommand.cs:46` |
| 异常处理器里的用法／解析错误 | `错误：{message}` | stderr | `Program.cs:79,85` |
| 未预期异常（退出码 1） | `[ERR] {message}`（无主体、无“未预期”提示） | stderr | `Program.cs:89` |
| 用户中断（退出码 130） | 先写一行空行，再写 `已中断。` | stderr | `Program.cs:110-114` |
| `--version` | 仅版本号，如 `2.10.0` | stdout | 实测；测试 `CliIntegrationTests.cs:17` |
| `--help` | Spectre 生成的帮助（当前为中文） | stdout | 测试 `CliIntegrationTests.cs:300-307` |
| Spectre 返回负数 | `Program` 静默改为退出码 2（无额外文字） | — | `Program.cs:104-108` |

### 3.6 已被测试与文档固定的契约

以下纯文本不得因为加样式而改变（`--quiet`、重定向后仍应满足）。汇总行的文本已按 §6.1 的 T5 改写，其余条目保持：

- 普通另存的 stderr 含 `[OK] note.txt -> note.normalized.txt`，并以精确的 `完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个` 结尾（`CliIntegrationTests.cs:32,35`）。
- diff 的 stderr 含 `[DIFF] note.txt` 与 `diff 预览，未修改文本文件`；stdout 是整个 diff，不得含 `0x1B`，不得有 BOM／CR（`CliIntegrationTests.cs:49-57`）。
- `-q --diff` 只隐藏 `[DIFF]`／`[SAME]`，保留 diff 正文与汇总（`CliIntegrationTests.cs:66-72`）。
- `[OK] diff 报告已保存：changes.diff`，且汇总含 `diff 报告：changes.diff`（`CliIntegrationTests.cs:93-94`）。
- 部分失败时含 `[ERR] bad.txt` 与 `失败 1 个`（`CliIntegrationTests.cs:195-196`）。
- 目录递归时 `[OK] src/file1.txt` → `file2` → `file10` 的行顺序与自然排序一致（`CliIntegrationTests.cs:272-275`）。
- 汇总文本精确相等（`RunnerTests.cs:45`）；`[OK] diff 报告已保存` 以 `[OK] ` 开头（`RunnerTests.cs:220`）。
- `--version` 的 stdout 精确为版本号、stderr 为空（`CliIntegrationTests.cs:17-18`）。

### 3.7 问题清单

| 编号 | 问题 | 证据 | 影响 | 处理 |
| --- | --- | --- | --- | --- |
| G1 | 完全没有样式：三种人类输出都是裸 `WriteLine`。 | `ConsoleReporter.cs:24-28` | 标签、正文、路径等权；谈不上“美化”。 | §4.5 |
| G2 | 错误出口分散：runner、commands 经 `IUserOutput`，`Program` 却直接 `Console.Error`。 | `Program.cs:79,85,89,112-113` | 无法在一个地方统一颜色／转义／测试；旁路可能丢格式。 | §4.1、§4.9 |
| G3 | 两套错误语法：`错误：…` 与 `[ERR] …`；且文件错误用了半角冒号。 | commands :46；`Program.cs:89`；`TextJobRunner.cs:305` | 机器解析和肉眼都不一致。 | §4.4、§4.6、§6 |
| G4 | 没有转义与宽度约定。路径、异常消息是原样插值的；一旦改用 Spectre markup，`[`、`]` 会被当标记；Spectre 还可能按终端宽度自动折行。 | 所有 `$"…{srcLabel}…"` 插值；`ConsoleReporter` 目前不折行 | 含 `[x]` 的路径可能报 markup 异常；长路径／汇总被折行，测试契约失效。 | §4.5 STY-04、STY-05 |
| G5 | 静默语义只在代码里：`-q` 会隐藏 `[OK] diff 报告已保存` 和权限提示（它们属于 Info），但错误、汇总、diff 正文保留。 | `TextJobRunner.cs:68,282-286`；`docs/reference-design.md:98` | 用户不能预知 `-q` 到底隐藏什么。 | §4.8 |
| G6 | 汇总中的“更新”在 diff／dry-run 下表示“将更新”，要靠文末灰色的原文首前缀区分。 | `TextJobRunner.cs:150-152,187-191,322-338` | 单独截取汇总行时含义易误读。 | §4.7 |
| G7 | 取消时先打空行再打裸 `已中断。`，是唯一既不带标签又带前导空行的行。 | `Program.cs:110-114` | 与逐文件行语法不一致；无法着色。 | §4.7、§6 |
| G8 | 框架消息是中英混杂的原文，如 `Unknown option 'not-an-option'.`；未知编码还把 .NET 的长英文原因整体拼进中文句子。 | 实测输出；`TextCodecService.cs:252` | 同一条错误出现两种语言与超长段落。 | §4.4 FMT-06、§4.9 |
| G9 | `[INFO]`／`[WARN]` 没有定义，也没有任何 WARN 级输出。 | 全仓源码无这两个标签的输出点 | 以后要加“非致命提醒”时容易随手发明标签。 | §4.3（预留） |
| G10 | 规范缺位：设计文档 §12 只有一段概括，README 只零散写 `[SKIP]`／`[ERR]`；stdout 的 help／version 例外也未在“stdout 仅 diff”表述中说明。 | `docs/reference-design.md:366-390`；`README.md:110` | 无标准可照着实现或评审。 | 本文档 |

## 4. 标准输出规则（规范稿）

### 4.1 单一出口与输出顺序

- **OUT-01** 所有面向用户的状态、错误、汇总**必须**经 `IUserOutput`（或其继任的统一输出出口）写出。命令、服务、`Program` **不得**直接 `Console.Error.WriteLine`。`Program` 的用法错误、未预期异常与中断行也必须走同一出口。唯一例外是 `WriteDiff` 的原始字节直写。
- **OUT-02** 业务层只提供语义值（标签、主体、源／目标路径、详情、单行化后的原因）；**不得**在调用点拼 Spectre markup。着色、转义、链接与降级集中在输出实现里。
- **OUT-03** 顺序固定：按计划顺序逐文件输出 → diff 报告保存行 → 汇总。逐文件错误就在原位置出现，不要攒到最后统一打印；取消时**不**打印汇总。
- **OUT-04** 一条事件**必须**恰好产生一行。同一事件不得既写 `错误：…` 又写 `[ERR] …`。
- **OUT-05** 退出码（0／1／2／130）才是机器判定依据；文字只供人读，解析器不应匹配自然语言。

### 4.2 通道、编码与字节

| 通道 | 允许的内容 | 格式 |
| --- | --- | --- |
| stdout | unified diff 正文；Spectre 生成的 `--help`、`--version` | diff 为原始 UTF-8、无 BOM、LF、**无 ANSI**；version 仅版本号 |
| stderr | 其它一切人类可读文本（标签行、错误、提示、报告保存行、汇总、中断行） | UTF-8 无 BOM，LF |

- **CH-01** stdout 只允许上述三类内容。除 diff 正文、help、version 外，**不得**写 stdout。
- **CH-02** 状态／错误／汇总／提示全部写 stderr；`--quiet`、`--diff` 不改变这个通道归属。
- **CH-03** 两条流都按 UTF-8（无 BOM）输出，行尾 LF。保持 `Program.cs:24-29` 现有的 UTF-8 设置与失败忽略策略。
- **CH-04** diff 正文的字节协议不得被样式化：不加 ANSI、不加前缀、不增删空行、不改变 LF。着色只发生在 stderr。
- **CH-05** `--version` 仍只输出干净版本号；`--help` 的版式由 Spectre 负责，不自定义主题。两者重定向时自然为纯文本。
- **CH-06** 选项名、编码名、路径、URL 等语法 token 保持原文；解释性文字用中文。

### 4.3 标签词表

| 标签 | 语义 | 标签色（仅终端） | `-q` | 调用点（目标） |
| --- | --- | --- | --- | --- |
| `[OK]` | 文件已写入，或 diff 报告已保存 | green | 隐藏 | 是 |
| `[SAME]` | 内容无需改动 | gray（可加 dim） | 隐藏 | 是 |
| `[SKIP]` | 主动跳过（二进制、权限不足、目标已存在） | yellow | 隐藏 | 是 |
| `[DRY]` | dry-run：将写入／将原地更新 | blue | 隐藏 | 是 |
| `[DIFF]` | diff 预览：将有差异 | aqua／cyan | 隐藏 | 是 |
| `[ERR]` | 逐文件／用法／未预期／报告写入失败 | red（可 bold） | **始终显示** | 是 |
| `[SUCCESS]` | 汇总行：运行已结束且无失败 | green | **始终显示** | 仅汇总行 |
| `[ERROR]` | 汇总行：运行已结束但有失败（退出码 1） | red（可 bold） | **始终显示** | 仅汇总行 |
| `[INFO]` | 说明性状态：备份状态、无操作提示 | gray | 隐藏 | 是（`fuck --status`） |
| `[WARN]` | 已完成但有非致命提醒：元数据未能还原等 | yellow | 应当显示 | 是 |

- **TAG-01** 标签**必须**是大写 ASCII 字母加半角方括号，位于行首；`]` 后恰好一个半角空格。标签与正文之间不得用制表符或全角空格。
- **TAG-02** 一行只用最具体的一个标签，**不得**并排多个标签（例如 `[OK][DIFF]`）。
- **TAG-03** `[SUCCESS]` 与 `[ERROR]` 是**汇总行专用**标签（§4.7：无失败 `[SUCCESS]`，失败 > 0 `[ERROR]`）；逐文件状态仍用 `[OK]`／`[ERR]`，两套不得混用。参考项目的 `[WARNING]` 不采用（本项目预留 `[WARN]`）；对应关系见附录 A。
- **TAG-04** `[INFO]`、`[WARN]` 自 1.3 起可用；`[WARN]` 只用于完成后不影响退出码的提醒，不能替代 `[SKIP]`／`[ERR]`。
- **TAG-05** **不得**用 emoji、✓／✗、`INFO:` 之类前缀代替标签；也不要引入颜色以外的第二套级别标记。
- **TAG-06** 表外标签（含 `[DONE]`、`[SUMMARY]`）不得临时使用。

### 4.4 行模板与标点

```text
逐文件状态   [TAG] {src}
             [TAG] {src} -> {dst}
             [TAG] {src}（{detail}）
             [TAG] {src} -> {dst}（{detail}）

有主体错误   [ERR] {subject}：{reason}
无主体错误   [ERR] {message}
报告保存     [OK] diff 报告已保存：{report}
汇总         [SUCCESS] 完成：更新 {U} 个，无变化 {N} 个，跳过 {S} 个，失败 {F} 个[；diff 报告：{report}]。[{原文首前缀}]
中断         已中断。
```

- **FMT-01** 一条事件占一行。原因中的 CR／LF／TAB 等**必须**压成单个半角空格后再输出；行内不得嵌入换行。
- **FMT-02** `[TAG]` 后恰好一个半角空格；行首不得缩进；行尾不得有多余空格。
- **FMT-03** 路径用 `PathDisplay.Display` 的结果（在 cwd 下显示相对路径，否则绝对路径，`Utils/PathDisplay.cs:5-31`），原样显示、不加引号。另存的箭头固定为 ` -> `（空格、连字符、大于号、空格），**不得**写成 `→`。
- **FMT-04** 说明只能是最后一个全角括号段 `（…）`，前面不加空格；一个状态行最多一个说明括号。
- **FMT-05** 中文行文用全角标点 `，。；：（）`。错误主体与原因之间用全角 `：`，**不得**用半角 `: `（这是对现状 `[ERR] {src}: {message}` 的修改）。仍用 ASCII 的只有：`[TAG]`、` -> `、`--选项`、路径、编码名、数字、URL 与代码标识符。
- **FMT-06** 逐文件状态行不以句号结尾；`[ERR]` 的原因保留原句自带标点，但不要在行尾重复再补一个 `。`。框架给出的英文原文（如 `Unknown option 'not-an-option'.`）照原样引用，不翻译、不再叠一层 `错误：`。
- **FMT-07** 计数用阿拉伯数字加 ` 个`（如 `失败 1 个`），不加千位分隔符。
- **FMT-08** 默认不打印异常类型名、堆栈、内部异常；`{reason}` 只取单行化后的 `Exception.Message`。只有显式诊断开关（见 §4.9）才允许额外信息。
- **FMT-09** 逐文件行之间不加空行、分隔线、表头或缩进；整份输出也不添加欢迎语与结尾装饰。
- **FMT-10** 汇总行与 `已中断。`（取消）是**终结行**：词形固定，不得改写成其它句子。汇总行以 `[SUCCESS]`（`失败 > 0` 时 `[ERROR]`）开头、接 `完成：…。`；取消行不带标签（见 §4.7）。
- **FMT-11** 汇总的 `。` 之后可紧跟 `[{原文首前缀}]`（无空格）；该段用半角方括号、整段灰色。`{原文首前缀}` 是去掉原文外层全角括号后的文字（`diff 预览，未修改文本文件` 或 `预览模式，未写入文件`），括号不得保留。没有首前缀的普通模式省略该段，不得写成 `[]`。

### 4.5 颜色与视觉样式

| 元素 | 样式（仅交互式 stderr） | 备注 |
| --- | --- | --- |
| 标签 | 按 §4.3 的标签色；无背景色 | 只给标签本身着色，不整行着色 |
| 正文与路径 | 终端默认前景 | 除成果物路径外不做额外修饰 |
| 成果物路径 | green + underline + OSC 8 链接 | 仅对已存在的结果文件／目录；链接不可用时退化为普通路径 |
| `[OK]`／`[SAME]` 的说明括号 | 默认；`[SAME]` 可整体 dim | |
| 汇总 | `[SUCCESS]` green（`失败 > 0` 时 `[ERROR]` red bold）；`完成：` bold；非零 `更新` 绿、`跳过` 黄、`无变化` 灰、`失败` 红 bold；`；diff 报告：` cyan，路径 green + underline + 链接；文末 `[{原文首前缀}]` 整段 gray | 计数为 0 用默认色；diff 报告路径按成果物链接处理 |
| `已中断。` | yellow | |
| `--help`／`--version` | Spectre 现状，不覆盖 | 重定向时无色 |

- **STY-01** 颜色只是增强。剥离 ANSI 转义与 OSC 8 链接控制序列后，文本**必须**与 §4.4／§4.6 的规范文本逐字相同。
- **STY-02** 只有 stderr 是交互终端且终端报告支持 ANSI／颜色时才着色；stderr 被重定向、`NO_COLOR` 非空、`TERM=dumb`、或终端不支持时**必须**输出纯文本。不新增仅供着色的 CLI 选项。
- **STY-03** 超链接**必须**是绝对 `file:///` URI（空格、方括号等要正确百分号编码），只挂在已存在的结果路径上；dry-run／diff 尚未创建的目标不得生成链接。链接不可用或重定向时只显示文字路径。
- **STY-04** 进入 Spectre markup 的动态文本（路径、异常消息、详情）**必须**经 `Markup.Escape`，或改用由 `Text` 片段组成的安全渲染。路径中的 `[red]` 之类必须按字面输出、不得抛异常。
- **STY-05** 不得自动折行或截断。一条记录必须占一个物理行，保留完整路径；需要显式固定输出宽度，不能沿用可能按窗口宽度折行的默认行为。
- **STY-06** 不使用背景色、闪烁、下划线整段正文等重装饰；不使用 Windows AccentColor 动态主题色。
- **STY-07** 正常执行**不得**引入进度条、spinner、`Status`、表格或光标控制。帮助里的 Spectre 表格不在此限。
- **STY-08** 着色失败或能力判断异常时降级为纯文本，**不得**因此丢行或改变退出码。

### 4.6 规范文案一览

占位符：`{src}`／`{dst}`／`{report}` 为显示路径；`{reason}` 为单行化的异常消息；`{message}` 为完整文案。未标记“变更”的文字保持现状。

| 事件 | 规范文本 | 相对现状 |
| --- | --- | --- |
| 另存成功 | `[OK] {src} -> {dst}` | 不变 |
| 原地成功 | `[OK] {src}（已原地更新）` | 不变 |
| 无变化 | `[SAME] {src}（内容无需改动）` | 不变 |
| 疑似二进制跳过 | `[SKIP] {src}（疑似二进制文件）` | 不变 |
| 另存目标已存在 | `[SKIP] {src} -> {dst}（目标已存在，使用 --force 覆盖）` | 不变 |
| 缺读取权限跳过 | `[SKIP] {src}（当前用户无读取权限，已跳过；请放行读取权限后重试，或加 --force 临时授权）` | 不变 |
| 缺写入权限跳过 | `[SKIP] {src}（当前用户无写入权限，无法原地替换，已跳过；请改用另存模式写入新文件，或加 --force 临时授权）` | 不变 |
| dry-run 原地 | `[DRY] {src}（将原地更新）` | 不变 |
| dry-run 另存 | `[DRY] {src} -> {dst}` | 不变 |
| diff 有差异 | `[DIFF] {src}（将修改）` | 不变 |
| 文件失败 | `[ERR] {src}：{reason}` | **变更**：半角 `:` → 全角 `：` |
| diff 报告已保存 | `[OK] diff 报告已保存：{report}` | 不变 |
| diff 报告写入失败（文件） | `[ERR] 无法写入 diff 报告（{report}）：{reason}` | 不变 |
| diff 报告写入失败（stdout） | `[ERR] 无法写入 diff 报告（标准输出）：{reason}` | 不变 |
| 用法／预检错误（2） | `[ERR] {message}` | **变更**：删除 `错误：` 前缀 |
| 框架解析错误（2） | `[ERR] {原始英文消息}` | **变更**：删除 `错误：` 前缀，英文原文不改 |
| 未预期异常（1） | `[ERR] 未预期错误：{message}` | **变更**：补“未预期错误”主体 |
| 中断（130） | `已中断。`（单行，无前导空行） | **变更**：去掉前导空行 |
| 汇总 | `[SUCCESS] 完成：更新 {U} 个，无变化 {N} 个，跳过 {S} 个，失败 {F} 个[；diff 报告：{report}]。[{原文首前缀}]` | **变更**：加 `[SUCCESS]` 标签与句末句号；原文首前缀去括号后移至文末灰色方括号；失败 > 0 时标签用 `[ERROR]` |

### 4.7 汇总与终结行

汇总行（终结行）统一采用下列格式：

```text
[SUCCESS] 完成：更新 {U} 个，无变化 {N} 个，跳过 {S} 个，失败 {F} 个[；diff 报告：{report}]。[{原文首前缀}]
```

- **SUM-01** 无失败时，汇总行必须依次为：`[SUCCESS]`、一个半角空格、`完成：`、完成状态、全角句号 `。`；有原文首前缀时紧跟 `[{原文首前缀}]`（无空格）。不得在 `完成：` 与完成状态之间加空格。
- **SUM-02** 完成状态由 §3.4 的四项计数组成，顺序和措辞固定：`更新 {U} 个，无变化 {N} 个，跳过 {S} 个，失败 {F} 个`；有 diff 报告时在句号前追加 `；diff 报告：{report}`。`{完成状态}` 只包含这些内容，不加“成功完成”等主观词。
- **SUM-03** `{原文首前缀}` 是现行汇总行首的原文，但必须去掉其最外层全角括号：`diff 预览，未修改文本文件` 或 `预览模式，未写入文件`。把去括号后的这段文字放在句末半角方括号内，整段着灰色。普通模式没有首前缀，整个 `[…]` 省略，不得输出空 `[]`。`--diff` 与 `--dry-run` 同时给出时只保留 `--diff` 前缀。例：`[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。[diff 预览，未修改文本文件]`
- **SUM-04** `；diff 报告：{report}` 只在报告确实保存成功时追加（位于 `失败 {F} 个` 之后、句号之前）；报告写入失败不得出现该后缀，并计入 `失败`。`diff 报告：` 用 cyan，报告路径按成果物链接处理，但纯文本必须保持不变。
- **SUM-05** 汇总永远是同一次运行的最后一行；`-q` 下也打印。取消时不打印汇总，只输出 `已中断。`。
- **SUM-06** 计数语义按 §3.4：`更新` 在 diff／dry-run 下分别表示“将有差异”／“将写入”，由文末灰色原文首前缀说明；不改词。
- **SUM-07** 着色按 §4.5：`[SUCCESS]` 绿、`[ERROR]` red bold；`完成：` bold；非零 `更新` 绿、`跳过` 黄、`无变化` 灰、`失败` 红 bold；`；diff 报告：` cyan、路径 green + underline + 链接；文末 `[{原文首前缀}]` 整段灰。计数为 0 用默认色。
- **SUM-08** 当 `失败 {F} > 0` 时，汇总行标签必须由 `[SUCCESS]` 换为完整的 `[ERROR]`（句式、颜色规则不变，`[ERROR]` 为 red bold）；逐文件失败仍用 `[ERR]`，两套标签不得混用。`失败 = 0` 时不得用 `[ERROR]`。
- **SUM-09** 不得恢复旧写法 `[文首前缀]完成：…`（前缀在前、无句号、无标签）；`完成：` 必须保留，哪怕退出码为 1。

#### 4.7.1 `fuck` 恢复命令的专用行

`fuck` 不沿用四项文本作业计数，使用以下模板；无失败用 `[SUCCESS]`，有失败用 `[ERROR]`。

- 结束行：`恢复完成：恢复 {R} 个文件，删除 {D} 个，创建目录 {C} 个，移除目录 {M} 个，清理临时文件 {T} 个，失败 {F} 个。`
- 恢复预览结束行在“恢复预览：”后使用同一计数句式，并以 `[预览模式，未恢复文件]` 结尾。
- 每个恢复操作成功用 `[OK] {动作}：{path}`；预览用 `[DRY] {动作}：{path}`，动作包括恢复文件、恢复符号链接、删除本次运行新建的文件、创建目录、移除本次运行新建的空目录、删除已登记的临时文件。
- `--status` 以多行 `[INFO]` 显示备份路径、备份时间、原命令、工作目录和原始参数。无论是否存在可用备份，都先输出 `[INFO] 备份路径：{path}`；尚无备份时随后输出 `[INFO] 尚无备份。` 并返回 0；恢复点不可用或无法取得共享读锁时随后输出 `[ERR]` 并返回 1。路径本身无法解析或环境变量覆盖值无效时，直接输出 `[ERR]` 并返回 1，不能伪造路径。`--dry-run` 不修改文件；空计划用 `[INFO] 没有需要执行的恢复操作。`。
- 不修改退出码的提醒用 `[WARN]`；本次新建的目录仍非空时用 `[SKIP]` 并保留该目录。

### 4.8 `--quiet` 与模式可见性

| 输出 | 默认 | `-q` |
| --- | --- | --- |
| 逐文件 `[OK]`／`[SAME]`／`[SKIP]`／`[DRY]`／`[DIFF]` | 显示 | 隐藏 |
| `[OK] diff 报告已保存：…` | 显示 | 隐藏 |
| 任何 `[ERR]`（逐文件、用法、未预期、报告写入） | 显示 | **显示** |
| 汇总（`[SUCCESS]`／`[ERROR]` 终结行） | 显示 | **显示** |
| diff 正文（stdout） | 显示 | **显示** |
| `--help`／`--version` | 显示 | 显示 |
| `已中断。` | 显示 | 显示 |

- **QUIET-01** `-q` 只隐藏逐文件状态行（包括报告已保存行与权限提示等 Info 级说明），**不得**隐藏 `[ERR]`／`[ERROR]`、汇总和 diff 正文。
- **QUIET-02** `-q` 不改变退出码、不改变处理行为，也不改变 stderr／stdout 通道归属。
- **QUIET-03** 权限不足的提示属于 `[SKIP]` 的括号详情，随 `[SKIP]` 一起被 `-q` 隐藏；这是有意为之。
- **QUIET-04** `--diff` 优先于 `--dry-run`；两种预览都不写文本文件，`[DIFF]`／`[DRY]` 的状态语义不能混用。

### 4.9 错误与退出码

| 类别 | 触发 | 规范输出 | 退出码 | 后续 |
| --- | --- | --- | --- | --- |
| 用法／预检错误 | 参数、路径、冲突、未知编码等 `UsageException`；Spectre 解析错误 | `[ERR] {message}` | 2 | 不进入文件处理 |
| 逐文件失败 | `TextProcessingException`、`IOException`、`UnauthorizedAccessException`、`SecurityException` | `[ERR] {src}：{reason}` | 1（只要有失败） | 记失败并继续其余文件 |
| diff 报告写入失败 | 原子写入异常 | `[ERR] 无法写入 diff 报告（…）：{reason}` | 1 | 计入失败，保留此前统计 |
| 未预期异常 | 其它异常 | `[ERR] 未预期错误：{message}` | 1 | 终止 |
| 用户中断 | Ctrl+C／取消令牌 | `已中断。` | 130 | 不打印汇总 |

- **ERR-01** 逐文件、用法、未预期与报告写入的失败行**必须**用 `[ERR]` 开头；有失败的汇总行**必须**用完整的 `[ERROR]`（§4.7）。原文中的 `错误：` 前缀在迁移后不得再出现。
- **ERR-02** `[ERR]`／`[ERROR]` 行永远不受 `--quiet` 影响，且永远写 stderr。
- **ERR-03** 逐文件失败是“单文件失败”，不是进程崩溃；不得因为一行 `[ERR]` 就停止后续文件。
- **ERR-04** 未预期异常默认只打印单行消息；允许在未来引入显式诊断开关（例如环境变量 `RANATEXTTOOL_DEBUG=1`）才用 `WriteException(ex, ExceptionFormats.ShortenEverything)` 打到 stderr。该开关不属于本规范契约，引入前须更新本规范。
- **ERR-05** 框架解析错误的消息是英文，保留原文并加 `[ERR] ` 前缀即可；不要去翻译或改写其中的选项 token。
- **ERR-06** 退出码映射保持 `docs/reference-design.md` §3.2 不变：0 全部成功（含跳过／无变化／diff 预览），1 至少一个失败，2 用法错误，130 中断。
- **ERR-07** 不要同时打印“汇总”和“错误”两种相互矛盾的结论；失败由失败汇总（`[ERROR]` 标签 + `失败 N 个`）与退出码共同表达。

### 4.10 禁止事项速查

- 不得向 stdout 写状态文字或 ANSI（diff 正文／help／version 除外）。
- 不得因为加样式改变重定向后的纯文本（§6 的迁移项除外）。
- 不得在逐文件行中加入时间戳、日志级别、线程号、序号或 emoji。
- 不得默认打印堆栈、异常类型、内部异常；不得把多行异常原样打到状态行里。
- 不得使用进度条／spinner／清行／光标定位，除非本规范修订后另有规定。
- 不得让同一事件同时出现 `错误：` 与 `[ERR]`；不得删除 `[ERR]` 的标签改用中文前缀。
- 不得在含路径或异常消息的 Spectre markup 中直接插值而不转义。
- 不得把 `<b>`、ANSI 转义序列之类硬编码进文案字符串；样式由样式表给出。
- 不得把汇总专用标签 `[SUCCESS]`／`[ERROR]` 用于逐文件行，也不得用 `[OK]`／`[ERR]` 代替汇总标签。

## 5. 目标示例（重定向后的纯文本）

交互终端只在上色层面与下面不同（§4.5）；下面展示的都是去掉 ANSI 后的规范文本。

### 5.1 普通另存

```text
$ RanaTextTool normalize note.txt
[OK] note.txt -> note.normalized.txt
[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。
```

### 5.2 diff 预览（stdout 与 stderr 分开）

```text
$ RanaTextTool normalize note.txt --diff
# stderr
[DIFF] note.txt（将修改）
[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。[diff 预览，未修改文本文件]

# stdout（原字节，无 ANSI）
--- a/note.txt
+++ b/note.txt
@@ -1,1 +1,1 @@
-  a  
+a
```

保存 diff 报告时（如 `--diff-output changes.diff`），完成状态会带上报告路径，diff 预览前缀仍在文末灰括号内：

```text
[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个；diff 报告：changes.diff。[diff 预览，未修改文本文件]
```

### 5.3 dry-run 加静默

```text
$ RanaTextTool normalize note.txt --dry-run -q
[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。[预览模式，未写入文件]
```

### 5.4 部分失败（继续处理其余文件）

```text
$ RanaTextTool normalize bad.txt good.txt --in-place
[ERR] bad.txt：无法自动识别文件编码（已尝试 UTF-8 与 GB18030）；请用 --decode 指定，例如 --decode gbk
[OK] good.txt（已原地更新）
[ERROR] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 1 个。
```

### 5.5 用法错误（退出码 2）

```text
$ RanaTextTool normalize note.txt --in-place --output out.txt
[ERR] --in-place 不能与 --output/--outdir 同时使用。

$ RanaTextTool normalize note.txt --not-an-option
[ERR] Unknown option 'not-an-option'.
```

### 5.6 中断（退出码 130）

```text
^C
已中断。
```

### 5.7 help／version 通道

```text
$ RanaTextTool --version
2.10.0

# 帮助由 Spectre 生成，stdout，原样排版
$ RanaTextTool normalize --help
描述:
  批量规范化文本文件：…
```

## 6. 与现状的差异与兼容性

### 6.1 文本差异（仅这五处；其余文字一律不动）

| 编号 | 现状 | 规范 | 迁移方式 | 现有测试影响 |
| --- | --- | --- | --- | --- |
| T1 | `错误：{message}` | `[ERR] {message}` | 命令层与 `Program` 的用法／解析错误统一改前缀 | 现有测试只有消息子串断言（如 `请更换为 convert 命令`），不含 `错误：` 前缀本身；改前缀不影响 |
| T2 | `[ERR] {src}: {reason}` | `[ERR] {src}：{reason}` | 只改冒号 | 断言是 `[ERR] bad.txt` 子串，可通过 |
| T3 | `[ERR] {message}`（未预期） | `[ERR] 未预期错误：{message}` | 异常处理器补主体 | 无现有断言；需加测试 |
| T4 | 空行 + `已中断。` | 仅 `已中断。` | 去掉前导空行 | 无现有断言；需加测试 |
| T5 | `[文首前缀]完成：更新 {U} 个，无变化 {N} 个，跳过 {S} 个，失败 {F} 个[；diff 报告：{report}]` | `[SUCCESS] 完成：更新 {U} 个，无变化 {N} 个，跳过 {S} 个，失败 {F} 个[；diff 报告：{report}]。[{原文首前缀}]`（失败 > 0 用 `[ERROR]`；首前缀去全角括号） | 汇总行重排：加标签与句号、首前缀去括号后置灰显、diff 报告信息放入句号前；失败汇总用完整 `[ERROR]` | 旧汇总断言需更新（`CliIntegrationTests.cs:35,72,94,196`；`RunnerTests.cs:45` 等） |

### 6.2 纯样式变更（不改文字）

标签色、汇总强调、`[OK]` 目标路径的绿色下划线／链接、`已中断。` 的黄色等都属于纯样式；**重定向输出必须与今天的文本完全一致**（除 §6.1 的五处）。

### 6.3 建议迁移顺序

1. **阶段 A：样式层 + 汇总新格式**。给 `ConsoleReporter` 增加标签解析／语义着色、TTY／`NO_COLOR` 检测、转义、防折行；把 `Program` 的直写点接入统一出口；按 §4.7 重排汇总行（T5），并同步更新汇总断言。除此之外文本保持不变。
2. **阶段 B：其余文案统一**。按 §6.1 落 T1–T4，更新受影响的 README／设计文档／测试，并补上未预期异常与中断的断言。
3. **阶段 C：可选增强**。成果物路径的 OSC 8 链接、`[INFO]`／`[WARN]` 的正式启用（需先修订本规范）。

### 6.4 不变项

CLI 选项与别名、退出码、处理顺序、diff 字节协议、帮助版式、`--quiet` 的隐藏集合（当前即规范，不扩不缩）、汇总计数含义。

## 7. 实施指引与验收（v2.10.0 已实施）

### 7.1 建议动点

| 文件 | 变更 |
| --- | --- |
| `Infrastructure/ConsoleReporter.cs` | 人类文本的样式出口：标签 → 颜色映射、TTY／`NO_COLOR` 判定、`Markup.Escape`、固定宽度不折行；保留 `TextWriter`／`Stream` 注入和纯文本降级。 |
| `Services/Interfaces/IUserOutput.cs` | 保持四个方法不变即可先落地；若要彻底避免调用点拼文案，可增加按语义传参的方法（如 `FileUpdated(src, dst, inPlace)`），并同步 `RecordingOutput`。 |
| `Services/TextJobRunner.cs` | 只负责决定事件与提供字段，不拼最终样式；文件失败冒号改全角；汇总行按 §4.7 重排（`[SUCCESS]`／`[ERROR]` 完成：…。、首前缀去括号后灰显后置、diff 报告信息）。 |
| `Commands/NormalizeCommand.cs`、`ConvertCommand.cs` | 用法错误统一走规范出口（`[ERR] …`），不与 `Program` 的异常处理器重复格式化。 |
| `Program.cs` | 把 79、85、89、112-113 四处直写改走同一出口；去掉取消前的空行；未预期异常改用 `未预期错误` 主体。 |
| `docs/reference-design.md`、`README.md` | 更新 §12、退出码／输出相关段落并链接本规范。 |

实现要点（均为规则说明，不是代码片段）：

- 使用现成的 `Spectre.Console`（0.57.2）即可，不需要新增 NuGet 依赖；参考 RanaPdfTool 的 `AnsiConsole.Create(new AnsiConsoleSettings { Ansi = AnsiSupport.Detect, ColorSystem = ColorSystemSupport.Detect, Out = new AnsiConsoleOutput(Console.Error) })` 做 stderr 专用控制台。**不要**用默认 AnsiConsole 写状态（它写 stdout）。
- 业务层不得拼 markup；统一出口负责把标签映射成颜色、把路径做成安全链接、转义动态文本。
- 保留可注入的 writer 以便单测；不要只依赖静态 `AnsiConsole`。
- 设置／检测 `NO_COLOR`、`TERM=dumb`、重定向（`Console.IsErrorRedirected`）；能力探测失败即纯文本。
- 显式关闭自动折行；一条记录就是一个 `WriteLine`。
- 确保现有 `--diff` stdout 字节路径完全没有经过样式层。

### 7.2 验收清单

1. 重定向 stderr，去除所有 ANSI 后，与 §4.6 目标文案逐字一致；所有现有集成测试通过（T1–T5 的断言按迁移更新）。
2. stdout：无 diff 时为空；有 diff 时字节与改动前完全一致，仍无 BOM／CR／`0x1B`。
3. 交互终端（或强制颜色）下，标签、汇总行（含完成状态与 diff 信息的强调）、成果物路径按 §4.5 显示；`NO_COLOR`、`TERM=dumb`、重定向时全为纯文本。
4. 路径含 `[`、`]`、空格、Unicode、超长路径时：不抛 markup 异常、不折行、不截断、链接 URI 正确。
5. `-q` 的可见性符合 §4.8 矩阵；汇总行符合 §4.7 的新模板（`[SUCCESS]`／`[ERROR]` 汇总专用标签、句号、文末灰显且去括号的原文首前缀、句号前的 diff 报告信息）。
6. 用法错误、逐文件失败、报告写入失败、未预期异常、中断分别输出 §4.9 的文案与退出码（2／1／1／1／130）；不再出现 `错误：`。
7. 新测试覆盖：纯文本快照、颜色开启、`NO_COLOR`、特殊字符路径、长路径不折行、stdout 不受样式影响。

### 7.3 非目标

不改文本算法、编码、diff 内容、退出码语义与 CLI 选项；不重写帮助版式；不新增进度条；不为本规范引入第三方日志框架。

## 附录 A：RanaPdfTool 标签 → 本规范标签

| 参考标签（参考语义） | 本规范 | 说明 |
| --- | --- | --- |
| `[SUCCESS]` | 汇总行 `[SUCCESS] 完成：…`（无失败） | 汇总专用标签；逐文件成功仍用 `[OK]` |
| `[ERROR]` | 汇总行 `[ERROR] 完成：…`（失败 > 0） | 汇总专用标签；逐文件／用法／未预期失败仍用 `[ERR]`，两者不得混用 |
| `[WARNING]` | `[WARN]` | 用于元数据等非致命恢复提醒 |
| `[INFO]` | `[INFO]` | 用于 `fuck --status` 与说明性提示 |

语法定律照搬参考：标签在行首、空格接正文、颜色只增强语义、产物路径可链接、错误走 stderr。汇总行的 `[SUCCESS]`／`[ERROR]` 与逐文件行的 `[OK]`／`[ERR]` 是两套刻意分开的标签，不可互相替换。

## 附录 B：一页速查卡

```text
行首：[TAG] + 一个空格。标签全大写，只用一个。
逐文件标签：[OK] [SAME] [SKIP] [DRY] [DIFF] [ERR]；说明／提醒：[INFO] [WARN]
汇总标签：[SUCCESS]（无失败）/ [ERROR]（失败>0），不用于逐文件
另存：[OK] 源 -> 目标
原地：[OK] 源（已原地更新）
无改：[SAME] 源（内容无需改动）
跳过：[SKIP] 源（原因）
预览：[DRY] 源 -> 目标 / [DIFF] 源（将修改）
失败：[ERR] 源：原因 ／ [ERR] 说明
报告：[OK] diff 报告已保存：路径
汇总：[SUCCESS] 完成：更新 U 个，无变化 N 个，跳过 S 个，失败 F 个。[diff 预览，未修改文本文件]
汇总失败：失败>0 时标签换 [ERROR]；文末原文首前缀去掉括号、整段灰显，普通模式省略。
中断：已中断。
通道：stdout 只放 diff 正文（以及 help／version）；其余全在 stderr。
颜色：仅交互式 stderr；重定向／NO_COLOR／TERM=dumb → 纯文本；剥掉 ANSI 后文本不变。
禁止：错误：前缀、堆栈（默认）、emoji、时间戳、进度条、折行、markup 注入。
```

---

证据索引：`docs/reference-design.md` §12；`README.md:110,130-144`；`Infrastructure/ConsoleReporter.cs`；`Services/Interfaces/IUserOutput.cs`；`Services/TextJobRunner.cs:60-91,105-306,316-339`；`Program.cs:70-116`；`Commands/NormalizeCommand.cs:44-48`、`Commands/ConvertCommand.cs:44-48`；`tests/RanaTextTool.Tests/CliIntegrationTests.cs`、`RunnerTests.cs`；`../RanaPdfTool/Utils/AnsiConsoleExtension.cs`、`CliGuard.cs`、`ColorHelper.cs`、`MarkupHelper.cs`、`Program.cs`、`Commands/MergeCommand.cs`、`ResizeCommand.cs`、`ExtractCommand.cs`。
