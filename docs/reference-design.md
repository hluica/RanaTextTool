# RanaTextTool 设计文档

> 当前版本：2.16.2  
> 本文档描述当前 `.NET 10` 实现的架构、行为契约和主要设计；安装与日常使用见 [README](../README.md)。  

## 1. 项目定位

RanaTextTool 是一个批量文本规范化与本地简繁转换命令行工具：`normalize` 对文件或目录执行固定规则的清理，`convert` 在完全本地的环境中进行简体／繁体转换；两个命令共用只读 diff 预览、`--dry-run` 与报告输出。

设计目标：

- 用一套固定、可预测的规则清理行首行尾空白、不可视字符（零宽、格式控制与常见控制字符）、全角字母数字、半角符号和连续标点（句点、逗号、间隔号），并合并连续的 `%`。
- 提供完全本地的简体↔繁体转换，复用全部文件作业选项，并明确区分规范化模块与转换方向。
- 尽量保留输入文件的编码、BOM、字节序、换行符以及选区之外的行。
- 通过另存为默认行为、冲突预检、原子写入和明确的退出码降低批量处理风险。
- 将纯文本规则与文件系统、编码、diff、写入和终端展示分离，便于单元测试与替换实现。
- 作为 .NET 全局工具发布：单 `csproj`，`PackAsTool`，不依赖解决方案文件。

当前版本明确不处理或不做：

- 不处理 PDF、Word、Excel 等复合文档，仅处理纯文本文件。
- 只在当前用户的本地备份目录保留最近一次真正写入的运行前恢复点，不提供多代文件历史；备份与 `fuck` 的完整规则见 [fuck 命令设计](fuck-command-design.md)。备份根迁移、环境变量覆盖与 `--status` 路径显示自 v2.13.0 实现，2.11.0 的原实现使用系统临时目录。不做自动字符集纠错，也不根据文件扩展名猜测处理规则。
- 不移除或归一化原有换行符，不增加或删除文件行数（未选中的行完全原样保留）。
- 不提供并行文件流水线或流式大文件处理；当前实现按顺序逐文件处理，每个文件完整读入内存。
- 不做语言翻译，不自动检测简体／繁体方向，不提供台湾／香港用语变体、标点转换或编码转换。

## 2. 项目与发布设定

`RanaTextTool.csproj` 的主要设定如下：

| 设定 | 当前值 | 说明 |
| --- | --- | --- |
| `OutputType` / `TargetFramework` | `Exe` / `net10.0` | 控制台可执行程序。 |
| `ImplicitUsings` / `Nullable` | `enable` / `enable` | 强制空值检查。 |
| `AllowUnsafeBlocks` | `true`（主工程与测试工程） | 用于 Unix libc 文件身份与元数据互操作，以及 `LibraryImport` 源生成的封送代码。 |
| `GenerateDocumentationFile` / `NoWarn` | `true`（`Directory.Build.props`） / `CS1591` | 构建期检查 IDE0005 未使用 using；项目不要求公共 API 的 XML 注释。 |
| `PackAsTool` / `ToolCommandName` | `true` / `RanaTextTool` | 可安装为 dotnet global tool。 |
| `PackageOutputPath` | `./nupkg` | 打包输出位置。 |
| `PackageReadmeFile` | `README.md` | 包内包含自述文件。 |
| `Version` | `2.16.2` | 当前发布版本。 |
| `IncludeSourceRevisionInInformationalVersion` | `false` | `--version` 只显示干净版本号。 |
| `ServerGarbageCollection` / `ConcurrentGarbageCollection` | `true` / `true` | 服务型和并发 GC。 |
| `DefaultItemExcludes` | 追加 `tests/**`、`.docs-local/**`、`.dotnet-cli-home/**`、`.nuget/**`、`nupkg/**` | 测试项目源码与仅本地目录不进入主项目编译与打包。 |
| 解决方案文件 | `RanaTextTool.slnx` | 组织主工程与测试工程；CI 使用解决方案还原、构建与测试。 |
| `EnforceCodeStyleInBuild` | `true`（`Directory.Build.props`） | 构建时将 IDE 代码风格诊断报告为警告；CI 以 `TreatWarningsAsErrors=true` 阻断不符合风格的代码。 |

代码风格由根目录 `.editorconfig` 定义（缩进、命名、`var`、表达式主体、集合表达式等）；`dotnet format` 用于自动修复，CI 通过 `dotnet format RanaTextTool.slnx --no-restore --verify-no-changes --severity warn` 校验格式。

当前包引用：

| 依赖 | 版本 | 用途 |
| --- | --- | --- |
| `Spectre.Console` | 0.58.0 | 终端输出与帮助渲染。 |
| `Spectre.Console.Cli` | 0.58.0 | 命令、参数与设置绑定。 |
| `Microsoft.Extensions.DependencyInjection` | 11.0.1 | 组合根依赖注入。 |
| `NaturalSort.Extension` | 4.4.1 | 目录扫描自然排序。 |
| `DiffPlex` | 1.9.0（Apache-2.0） | 行级差异计算与 unified diff 渲染。 |
| `OpenccNetLib` | 1.8.0（代码 MIT；内嵌 OpenCC 词库 Apache-2.0） | 本地简繁转换；词典内嵌，不依赖外部词典文件。 |

GB18030／GBK 所需的 `System.Text.Encoding.CodePages` 与 `CodePagesEncodingProvider` 由 .NET 10 运行时提供，因此项目不单独引用该 NuGet 包。
Windows ACL 通过 .NET 10 共享框架中的 `System.Security.AccessControl` 与 `System.IO.FileSystem.AccessControl` 实现，不新增 NuGet 包引用。
OpenccNetLib 的传递依赖 `System.Formats.Cbor` 8.0.2、`ZstdSharp.Port` 0.9.1 均为 MIT；第三方许可全文见 [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)。

常用命令：

```bash
dotnet restore RanaTextTool.slnx --locked-mode
dotnet format RanaTextTool.slnx --verify-no-changes --severity warn
dotnet build RanaTextTool.slnx
dotnet test tests/RanaTextTool.Tests/RanaTextTool.Tests.csproj
dotnet pack RanaTextTool.csproj
```

## 3. CLI 契约

```text
RanaTextTool normalize <INPUT...> [options]
RanaTextTool convert <INPUT...> (--to <simplified|traditional> | --s2t | --t2s) [options]
```

`normalize` 与 `convert` 是两个业务命令；`--help` 和 `--version` 由应用根提供。解析器使用严格模式，未知选项属于用法错误。下表是两个命令共用的文件作业选项；`convert` 另有三个互斥的方向选项。

| 选项 | 说明 |
| --- | --- |
| `INPUT...` | 一个或多个文件或目录；无输入为用法错误 2。 |
| `--s2t` | 仅 `convert`：简体 → 繁体。 |
| `--t2s` | 仅 `convert`：繁体 → 简体。 |
| `--to SCRIPT` | 仅 `convert`：`simplified`（繁体 → 简体）或 `traditional`（简体 → 繁体）；忽略大小写与首尾空白，也可写成 `--to=simplified`。 |
| `-i, --in-place` | 原地原子替换；源文件需可读可写，不可写时跳过；不能与 `-o` 或 `--outdir` 同用。 |
| `-o, --output PATH` | 仅一个非目录输入可用；与 `--outdir` 互斥。 |
| `--outdir DIR` | 批量输出目录，保留目录内相对路径。 |
| `-r, --recursive` | 递归扫描目录。 |
| `--ext LIST` | 目录扫描扩展名白名单；与 `--all-files` 互斥。 |
| `--all-files` | 取消扩展名白名单；仍跳过隐藏项、符号链接和疑似二进制文件。 |
| `-m, --module, --modules LIST` | 启用指定规范化模块；可重复，可逗号分隔，接受中文逗号。`normalize` 默认全部；`convert` 未指定时不启用规范化，只做简繁转换。 |
| `--include RANGE` | 只处理 RANGE 内的行；另接受 `--include-lines`、`--lines-include`；可重复。 |
| `--exclude RANGE` | 跳过 RANGE 内的行；另接受 `--exclude-lines`、`--lines-exclude`；可重复，排除优先。 |
| `--decode ENC` | 强制输入解码编码；设置后不再自动识别，也不做二进制检测。未指定 `--encode` 时也用于输出。 |
| `--encode ENC` | 强制输出编码；不改变输入自动识别或疑似二进制跳过；未指定时沿用输入编码。 |
| `--force` | 允许覆盖已存在的另存目标或 diff 报告；允许临时调整读写权限以处理权限不足的文件（结束后恢复原权限）；不能覆盖任何输入文件。 |
| `--dry-run` | 只列计划，不写入；与 `--diff` 同给时 diff 优先。 |
| `--diff` | 只读预览，仅向 stdout 输出 unified diff。 |
| `--diff-output PATH`, `--diff-out PATH` | 保存 diff 报告并自动启用 `--diff`；`-` 表示 stdout。 |
| `-q, --quiet` | 隐藏逐文件进度，不隐藏错误、diff 正文和最终汇总。 |

`--diff-output -` 和 `--diff-output=-` 等价。程序在把参数交给 Spectre 解析前会把孤立的 `--diff-output -`／`--diff-out -` 改写为 `--diff-output=-`／`--diff-out=-`，避免被当作无名称选项。

`--s2t`、`--t2s` 与 `--to` 是 `convert` 专用选项，三者必须且只能指定一个。`NormalizeSettings` 也绑定这三个名字，但标记为隐藏且只用于拒绝：传入时不扫描或写入文件，返回退出码 2，并提示改用 `convert` 命令；它们不会出现在 `normalize --help` 中。

### 3.1 预检与执行顺序

1. Spectre 绑定命令对应的设置（继承公共 `TextJobSettings`），并调用其无 I/O 的 `Validate()`：检查输入、公共互斥选项、`--output` 的单输入约束；`convert` 还检查方向三选一及 `--to` 的取值，`normalize` 则先拒绝三个 `convert` 专用方向选项。
2. `OptionMapper.CreateRequest` 再次确认互斥约束，并解析模块、行区间、扩展名，形成 `TextJobRequest`；`normalize` 的 `TextTransformPlan` 只含默认全部模块，`convert` 默认不含规范化模块并带有必选的 `ScriptDirection`。
3. 如果指定了 `--decode` 和／或 `--encode`，先验证对应编码名称（两者可各自指定）；未知编码是用法错误 2。
4. `JobPlanner.Build` 解析路径、扫描目录、映射输出并完成所有冲突保护，形成 `JobPlan`。
5. 进入 `TextJobRunner.Run` 后，每个文件先做权限预检（见 10.3），通过或被 `--force` 临时授权后才读取和处理业务文件。

### 3.2 退出码

| 退出码 | 含义 |
| --- | --- |
| `0` | 全部成功；包括无变化、二进制跳过、权限不足跳过、目标已存在而跳过，以及 diff 预览成功。 |
| `1` | 至少一个文件处理失败或 diff 报告写入失败。 |
| `2` | 参数错误、未知模块、非法行区间、缺失／冲突／非法的转换方向、把 `convert` 专用选项传给 `normalize`、未知编码、输入不存在、路径／输出冲突。 |
| `130` | 用户中断。 |

## 4. 总体架构

```text
Program.cs（组合根：DI、Spectre CommandApp、取消处理、版本与最终退出码）
  └─ Commands/NormalizeCommand.cs / Commands/ConvertCommand.cs（用例入口：选项适配、预检、调用运行器）
       ├─ Settings/TextJobSettings.cs + NormalizeSettings / ConvertSettings + OptionMapper → TextJobRequest
       ├─ IJobPlanner → DirectoryScanner / PathResolver / PathDisplay / PathIdentity
       │                  → JobPlan（有序 TextJob 列表）
       └─ ITextJobRunner
            ├─ ITextCodecService → .NET 编码、BOM、二进制检测、重编码
            ├─ ITextTransformer → TextNormalizer（规范化）+ IScriptConverter → OpenCcScriptConverter
            │                    / LineSplitter / LineSelection / TextSemantics
            ├─ IUnifiedDiffService → 转义 + DiffPlex 行级 diff / UnidiffRenderer
            ├─ IFilePermissionService → FilePermissionService（access／ACL 探测与 --force 临时授权）
            ├─ IAtomicFileWriter → FileMetadataPreserver → Platform/UnixMetadataNative
            │                                                → Platform/WindowsAcl
            └─ IUserOutput → ConsoleReporter（Spectre 样式；stderr 状态；stdout 仅原始 diff）
```

一次运行的主流程：

1. `Program` 配置严格解析、应用版本、命令注册和异常处理的退出码映射。
2. `NormalizeCommand` 或 `ConvertCommand` 将各自设置转换为不可变 `TextJobRequest`，验证编码，调用 `IJobPlanner`。
3. `TextJobRunner` 按 `JobPlan` 顺序逐文件执行：权限预检（需要时用 `--force` 临时授权）→ 读字节 → 二进制判断 → 解码 → `ITextTransformer` 逐行执行可选的规范化与简繁转换 → 依据模式比较／生成 diff／编码 → 写盘或跳过，最后释放临时授权并恢复原权限。
4. 运行器累计 `RunSummary`，按需输出或保存 diff 报告，打印最终汇总；命令把 `HasFailures` 映射为退出码 0／1。

关键边界：`Models`、`TextNormalizer` 和 `TextTransformer` 是纯数据结构与纯计算，`OpenCcScriptConverter` 是唯一引用转换库的类型；命令层不实现文本算法；运行器不调用 `Environment.Exit`；Spectre 用于入口、参数绑定、帮助输出以及 stderr 的标签／汇总着色（stdout 的 diff 字节不经过 Spectre）。

## 5. 源码布局与职责

```text
RanaTextTool/
├─ RanaTextTool.csproj
├─ Program.cs
├─ README.md / THIRD-PARTY-NOTICES.md / .gitignore
├─ Commands/
│  ├─ NormalizeCommand.cs
│  └─ ConvertCommand.cs
├─ Settings/
│  ├─ TextJobSettings.cs             两个命令共用的选项与公共校验
│  ├─ NormalizeSettings.cs           convert 专用选项的隐藏拒绝入口
│  └─ ConvertSettings.cs             --to／--s2t／--t2s 三选一
├─ Models/
│  ├─ Exceptions.cs                  UsageException / TextProcessingException
│  ├─ NormalizationModules.cs       模块展开与有效开关
│  ├─ ScriptDirection.cs            方向枚举与三个方向选项的解析
│  ├─ TextTransformPlan.cs           规范化模块 + 可选转换方向
│  ├─ ExtensionFilter.cs            默认 67 种扩展名、--ext 解析
│  ├─ LineRange.cs                  任意精度区间解析与裁剪
│  ├─ LineSelection.cs              包含并集、排除差集
│  ├─ TextJobRequest.cs             已校验的请求、TextJobKind
│  ├─ DecodedDocument.cs            文本、编码器、BOM、编码名
│  ├─ TextJob.cs                     TextJob / JobPlan
│  └─ RunSummary.cs                 JobOutcome / RunSummary
├─ Services/
│  ├─ Interfaces/                   用例边界接口
│  ├─ OptionMapper.cs
│  ├─ DirectoryScanner.cs
│  ├─ JobPlanner.cs
│  ├─ TextNormalizer.cs              单行规范化
│  ├─ TextTransformer.cs             拆行、选区、规范化 → 转换
│  ├─ OpenCcScriptConverter.cs       OpenccNetLib 的冻结实例适配
│  ├─ TextCodecService.cs
│  ├─ UnifiedDiffService.cs         DiffPlex 适配与无损行数组 chunker
│  ├─ AtomicFileWriter.cs
│  ├─ FileMetadataPreserver.cs
│  ├─ FilePermissionService.cs
│  ├─ TextJobRunner.cs
 │  └─ Platform/UnixMetadataNative.cs / Platform/WindowsAcl.cs
├─ Utils/
│  ├─ TextSemantics.cs              零宽集合、Unicode 判定、替换、diff 转义
│  ├─ LineSplitter.cs               CRLF／LF／CR 原行尾拆行
│  ├─ PathComparer.cs / PathDisplay.cs / PathIdentity.cs
│  └─ PathNaming.cs / PathResolver.cs
├─ Infrastructure/
│  ├─ ConsoleReporter.cs
│  └─ TypeRegistrar.cs / TypeResolver.cs
├─ docs/reference-design.md
└─ tests/RanaTextTool.Tests/         xUnit 测试项目
```

主要类型职责：

| 位置 | 职责 |
| --- | --- |
| `Program.cs` | 组合根：注册 DI、配置 `CommandApp`、错误／取消退出码、版本读取、`--diff-output -` 参数预处理。 |
| `Commands/NormalizeCommand.cs`、`Commands/ConvertCommand.cs` | 调用 `OptionMapper`、`IJobPlanner`、`ITextJobRunner`；把 `UsageException` 映射为 2、运行结果映射为 0／1。 |
| `Settings/TextJobSettings.cs`、`Settings/NormalizeSettings.cs`、`Settings/ConvertSettings.cs`、`Models/TextJobRequest.cs`、`Services/OptionMapper.cs` | 共享选项模型、`convert` 专用方向选项及拒绝入口、无 I/O 校验、文本作业请求。 |
| `Services/DirectoryScanner.cs`、`Services/JobPlanner.cs` | 自然排序扫描、去重、输出映射、覆盖与 diff 报告目标保护。 |
| `Models/NormalizationModules.cs`、`Models/ScriptDirection.cs`、`Models/TextTransformPlan.cs`、`Models/LineRange.cs`、`Models/LineSelection.cs`、`Services/TextNormalizer.cs`、`Services/TextTransformer.cs`、`Utils/TextSemantics.cs`、`Utils/LineSplitter.cs` | 模块闭包、方向解析、区间选择、单行规范化及逐行规范化 → 转换的文本流水线。 |
| `Services/OpenCcScriptConverter.cs`、`Services/Interfaces/IScriptConverter.cs` | 封装 OpenccNetLib 的冻结实例、方向专用 API、内嵌词典与异常边界。 |
| `Services/TextCodecService.cs` | 自动／显式编码、BOM／字节序保持、严格回退与二进制判断。 |
| `Services/UnifiedDiffService.cs` | DiffPlex 行级 diff 与 unified 渲染，输入转义、保真行数组和 LF 输出。 |
| `Services/AtomicFileWriter.cs`、`Services/FileMetadataPreserver.cs`、`Services/Platform/UnixMetadataNative.cs`、`Services/Platform/WindowsAcl.cs` | 同目录临时文件、落盘替换与平台元数据保留（含 Windows DACL 的捕获与恢复）。 |
| `Services/FilePermissionService.cs`（接口 `IFilePermissionService`） | 读取前权限预检；`--force` 临时授权租约与权限恢复（Unix `access(2)`／Windows 打开探测与 DACL、只读属性）。 |
| `Services/TextJobRunner.cs`、`Infrastructure/ConsoleReporter.cs` | 顺序执行模式、统计、diff 报告和 stdout／stderr 输出；`ConsoleReporter` 负责标签语义着色、汇总强调、成果物链接、转义与纯文本降级。 |

## 6. 数据模型与选项解析

### 6.1 模块与请求

`NormalizationModules` 在进入规范化前解析并展开为五个可执行开关：`TrimStart`、`TrimEnd`、`TrimZw`、`Fwidth`、`Replace`，另有全关的 `None`。`trim` 等价于三个 `trim_*`；`trim_start` 和 `trim_end` 都会补上 `trim_zw`；`all` 展开为全部五个开关。模块列表可用 ASCII 或中文逗号切分、可重复，同一选项重复出现取并集；空项或未知名称抛出 `UsageException`。传入空列表时，`normalize` 的默认值是 `All`，`convert` 的默认值是 `None`。

`OptionMapper` 把 `NormalizeSettings` 或 `ConvertSettings` 转成只读语义的 `TextJobRequest`。除路径、内容与 I/O 状态外，运行所需的 `TextTransformPlan`（规范化模块和可选的 `ScriptDirection`）、`TextJobKind`、行选区、扩展名、输出模式、编码、diff 目标和所有布尔开关都在此固定下来。

### 6.2 行区间

`LineRange` 用 `BigInteger` 保存端点，避免超长数字在校验或裁剪时溢出。区间语法为可选首尾空白包围的左括号／方括号、带可选正负号的整数、逗号、带可选正负号的整数和右括号／方括号：

- 两个端点都不能为 0，必须同号，绝对值小的写在前面；相等端点和空区间合法。
- 正整数从文件头计数，负整数从文件尾计数；括号决定对应端点是否包含。
- `LineSelection.Resolve(lineCount)` 先把包含区间换算成 1 起算闭区间并裁剪到 `[1, lineCount]`，取并集；没有 `--include` 时默认全文件。然后对排除区间取并集并做差集，**排除优先**。
- 没有选中任何行不报错，文件内容保持不变。

### 6.3 扩展名

`ExtensionFilter.Defaults` 是 67 项的不区分大小写扩展名白名单；`--ext` 按 ASCII 逗号切分，去掉空白并转小写，缺少前导点时自动补 `.`，空项忽略但整个列表不能为空。`--all-files` 直接取消过滤；显式给出的单个文件不经过扩展名过滤。

## 7. 文本规范化

### 7.1 行与行选区

`LineSplitter` 只把 CRLF、LF、CR 当作行尾，按最长匹配让 CRLF 保持为一个两字符行尾，并返回每一行的「内容 + 原始行尾」。空文本是 0 行；末尾一个行尾不会产生额外空行；连续空行各占一行；行尾不归一化。除 CR／LF 外的其他 Unicode 分隔符不拆行。

处理以原始行号为准：`TextTransformer` 先拆出全部行，调用 `LineSelection.Resolve`，再用递增游标判断当前 1 起算行号是否落在选区内。未选中的行按原内容原行尾直接复制；处理不会改变行数。选中行先交给 `TextNormalizer.NormalizeLine` 执行 7.2／7.3 的规则，再按 `TextTransformPlan.ScriptConversion` 决定是否进行简繁转换（详见第 15 节）。

文本按 Unicode 标量（`Rune`）扫描，避免拆开补充平面的代理对。

### 7.2 空白与不可视字符（trim 阶段）

- 行首／行尾空白裁剪使用 .NET 的 Unicode 空白判定（`string.TrimStart`／`TrimEnd`）；空白和类别遵循当前 .NET 运行时的 Unicode 规则。.NET 视为空白的字符清单见 Microsoft Learn 的 [Char.IsWhiteSpace 方法](https://learn.microsoft.com/zh-cn/dotnet/api/system.char.iswhitespace?view=net-10.0)。
- **始终删除的零宽／不可见格式字符**：U+00AD、U+061C、U+180E、U+200B、U+200E–200F、U+202A–202E、U+2060–206F、U+FEFF、U+17B4–U+17B5、U+13430–U+1343F、U+FFF9–U+FFFC、U+1BCA0–U+1BCA3、U+1D173–U+1D17A；其中 U+FFF9–FFFB 是行间注释锚点，U+FFFC 是对象替换字符。
- **始终删除的控制字符**：C0 控制字符 U+0000–U+0008、U+000B–U+000C、U+000E–U+001F，DEL（U+007F），以及 C1 控制字符 U+0080–U+009F（含 U+0085）。制表符 U+0009 和换行 U+000A、U+000D 不在删除名册中：CR／LF 由拆行处理，制表符在行内保留、仅在启用相应 trim 标志时作为行首尾空白裁剪。
- **附着型零宽字符**：U+034F、U+180B–180D、U+180F、U+200C–200D、U+FE00–FE0F、U+E0001、U+E0020–E007F、U+E0100–E01EF；只有在前面存在可附着基线时才保留。
- 清理是闭集判断，不以 Unicode 类别泛删。扫描时维护 `hasBase`：始终删除字符不改变状态；附着型仅在 `hasBase` 为真时输出且自身不改变状态；普通字符先输出，再按“Unicode 空白或 `UnicodeCategory.Control` → 重置；`NonSpacingMark`／`EnclosingMark` → 保持；其他 → 设为有基线”更新。组合重音因此仍附着在前一字符上。
- 可见字符不因本次扩充被误删：普通 Unicode 空白仍只在行首尾裁剪（行内保留），替换字符 U+FFFD、盲文空位 U+2800、Hangul 填充符等可见或布局占位字符保持原样。
- `trim_start`／`trim_end` 隐含启用 `trim_zw`；因此只启用其中一侧时，不可视字符仍从整行删除，只有未启用的行首或行尾空白部分保留。
- 启用任一 trim 标志时，`CleanLine` 按“不可视清理 → 可选行首裁剪 → 可选行尾裁剪”循环执行，直到结果不再变化；这样裁剪后露出的空白或孤立附着字符还能在下一轮处理。
- 完整码点与 Unicode 名称对照表（含零宽、格式、对象替换、C0／C1 控制字符与附着型零宽字符）见 [README 的 trim 清理字符清单](../README.md#trim-清理字符清单)。

### 7.3 `fwidth` 与 `replace`

- `fwidth` 只映射三段全角字符：U+FF10–FF19、U+FF21–FF3A、U+FF41–FF5A，逐字符减 `0xFEE0` 得到对应半角数字／字母；其他全角标点、符号和片假名不变。
- `replace` 先把 `~`、`*`、`#`、`_`、`$` 映射为 U+301C（`〜`）、U+FF0A（`＊`）、U+FF03（`＃`）、U+FF3F（`＿`）、U+FF04（`＄`）；随后把每行中连续两个及以上的半角点（`.`）、中文句号（`。`）、全角点（`．`，U+FF0E）、半角逗号（`,`，U+002C）、全角逗号（`，`，U+FF0C）或间隔号（`·`，U+00B7）的任意混合串整体替换为两个 U+2026（`……`），并把连续两个及以上的 `%`（U+0025）整体替换为单个 `%`。单个上述字符或 `%` 不变，已有省略号和全角 `％` 不变，序列不跨行。
- 执行顺序固定为 trim 阶段 → `fwidth` → `replace`，与模块在命令行中的书写顺序无关；未启用的阶段完全不执行。`convert` 也复用这三阶段作为可选预处理，之后才做简繁转换。

## 8. 编码、BOM 与二进制

### 8.1 自动识别、解码与编码选择

- 自动识别顺序：UTF-32 LE／BE BOM → UTF-8 BOM → UTF-16 LE／BE BOM → 严格 UTF-8 → 严格 GB18030。UTF-32 必须先于 UTF-16 判断，因为前者的 BOM 前缀与后者重叠。
- 使用 .NET 的 `UTF8Encoding`、`UnicodeEncoding`、`UTF32Encoding` 和 `CodePagesEncodingProvider`。UTF-8／GB18030 试探使用 `DecoderFallback.ExceptionFallback`，非法字节会抛出异常而不是用替换字符，从而触发下一候选或标记文件失败。
- `--decode`／`--encode` 的编码名会先去除首尾空白、统一小写并把 `_` 转成 `-`。程序自行识别的名称共 15 个：`utf-8`、`utf8`、`utf-8-sig`、`utf-16`、`utf16`、`utf-16-le`、`utf-16le`、`utf-16-be`、`utf-16be`、`utf-32`、`utf32`、`utf-32-le`、`utf-32le`、`utf-32-be`、`utf-32be`；其他名称交给 .NET `Encoding.GetEncoding` 的严格编码器，GB18030／GBK 等由运行时码表提供。.NET 支持的编码名称见 [Microsoft Learn 的 Encoding 编码列表](https://learn.microsoft.com/zh-cn/dotnet/api/system.text.encoding?view=net-10.0#list-of-encodings)。
- 输入编码：指定 `--decode` 时强制使用该编码，不做自动识别并跳过二进制判断；未指定时仍按上节自动识别，并在前 8 KiB 出现 NUL 且无受支持 BOM 时按疑似二进制计 `[SKIP]`。只指定 `--encode` 不会绕过这一判断。
- 输出编码：指定 `--encode` 时使用该编码；否则在指定 `--decode` 时沿用 `--decode`，两者都未指定时沿用自动识别的编码。自动保持原编码后若字符无法写回，严格编码错误会提示用 `--encode` 手动指定输出编码。
- BOM／字节序：未指定 `--encode` 时沿用解码结果。指定 `--encode` 且目标编码与当前编码相同时保留原 BOM 与字节序；换编码时不迁移旧 BOM，`utf-8-sig` 始终写出 UTF-8 BOM。UTF-16／UTF-32 泛名在输入带同族 BOM 时沿用原字节序，否则默认小端且不添加 BOM。

### 8.2 编解码结果与错误

`DecodedDocument` 包含解码后的文本、默认用于写回的严格 `Encoding`、原始 BOM 字节和编码显示名。`Encode` 未指定输出编码时直接使用这份编码与 BOM；指定 `--encode` 时按上述规则另行解析输出编码和 BOM。文件开头的 BOM 不属于文本内容，不会被 trim 阶段当作零宽字符删掉。

解码失败、写回字符不在目标编码中（如部分编码不能表示 `〜`）都转为该文件的 `TextProcessingException`，打印 `[ERR]` 后继续后续文件；最终退出码由是否有失败决定。diff 报告和 stdout 的 diff 文本始终是 UTF-8、无 BOM、LF，与输入编码无关。

## 9. 目录扫描、输出映射与覆盖保护

### 9.1 扫描与顺序

- `PathResolver` 展开 `~` 并转为绝对路径；显式输入的符号链接会解析到最终目标。不存在或既非文件也非目录为退出码 2。
- `DirectoryScanner` 默认不递归；递归时先处理当前目录的文件，再按自然排序进入子目录。文件名和子目录名都按 `StringComparer.OrdinalIgnoreCase.WithNaturalSort()` 排序（`file2` 在 `file10` 前）；多个输入根保持命令行顺序。
- 目录扫描跳过以 `.` 开头的文件和目录、约定的依赖／缓存目录（`.git`、`.hg`、`.svn`、`.venv`、`venv`、`env`、`node_modules`、`__pycache__`、`.tox`、`.mypy_cache`、`.ruff_cache`、`.pytest_cache`、`.idea`、`.vscode`）以及符号链接；目录发现的文件还要匹配扩展名白名单。显式文件不受扩展名白名单约束，但仍会经过二进制判断。
- 使用忽略不可访问项的目录枚举；路径按平台规则比较（Windows 不区分大小写，其他平台区分），按完整路径去重且保留首次出现。一个文件都没发现是退出码 2。
- 顺序直接决定逐文件诊断、diff 报告内容和统计的处理顺序。

### 9.2 输出映射

| 模式 | 目标路径 |
| --- | --- |
| `-i` | 源文件本身，原子替换。 |
| `-o PATH` | 指定的单个输出文件（只允许一个非目录输入）。 |
| `--outdir DIR` | 保留目录内相对路径；只有一个目录根时不加根名，多个目录根时加各自根目录名；显式文件直接放在 `DIR/文件名`。 |
| 默认（`normalize`） | 源文件同目录的 `stem + ".normalized" + 原最后扩展名`；如 `note.txt` → `note.normalized.txt`、`archive.tar.gz` → `archive.tar.normalized.gz`、`.bashrc` → `.bashrc.normalized`。 |
| 默认（`convert`） | 同样规则但后缀为 `.converted`；如 `note.txt` → `note.converted.txt`、`archive.tar.gz` → `archive.tar.converted.gz`。 |

`PathNaming.GetDefaultOutputPath` 接收默认后缀参数并自行实现扩展名拆分，保留尾点文件等边界，例如 normalize 的 `trail.` → `trail.normalized.`。`JobPlanner` 根据 `TextJobKind` 选择 `.normalized` 或 `.converted`；显式目标路径和 `--outdir` 不使用这个默认后缀。

### 9.3 冲突与覆盖保护

下列情况在运行前返回 2：

- 同一目标被多个输入映射。
- 非原地模式下，目标等于任一输入路径，或与某个输入是同一文件（硬链接）。`PathIdentity` 在 Unix 比较设备号与 inode，在 Windows 比较卷序列号与文件索引；`--force` 不越过这条保护。
- 目标是现有目录，或 `--output` 指向目录，或 `--outdir` 指向文件。
- `--diff-output` 指定的报告路径等于输入路径、与输入是硬链接、是已存在目录，或已存在且未给 `--force`。

另存目标已存在但未给 `--force` 时不是致命冲突：该文件记 `[SKIP]`，退出码仍为 0。`--force` 仅影响已存在的普通另存目标与 diff 报告文件。

## 10. 运行模式与写入安全

### 10.1 模式矩阵

| 模式 | 读取／计算 | 写入行为 |
| --- | --- | --- |
| 普通另存（默认、`-o`、`--outdir`） | 解码并规范化。 | 即使文本与原来相同也写出副本；目标存在且无 `--force` 时跳过；写出前检查可编码性。 |
| 原地（`-i`） | 解码并规范化。 | 无变化则 `[SAME]`，完全不写（inode、mtime、元数据均不动）；有变化才编码、原子替换并保留元数据。 |
| `--dry-run` | 仍读入、解码、规范化并先应用“原地不变／目标已存在”判断。 | 其余报 `[DRY]` 并计为更新；不编码、不检查写回编码、不建目录、不写文件。 |
| `--diff`／`--diff-output`（自动启用） | 只读；仅在内容变化时生成 diff，否则 `[SAME]`。 | 不写任何文本文件，不创建 `-o`／`--outdir` 目标；忽略另存目标是否存在及 `--force`，但计划阶段的路径冲突检查仍执行；不做写回编码检查。 |

`--diff` 优先于 `--dry-run`。即使同时提供 `-i`、`-o` 或 `--outdir`，预览也不会写目标文本。

所有读取模式在真正读入字节前都会先做权限预检（见 10.3）；`-i` 还会额外检查写权限。权限不足且未给 `--force` 的文件记 `[SKIP]`，退出码仍为 0。

### 10.2 原子写入与元数据

- 所有落盘统一走 `AtomicFileWriter`：按需创建父目录，在目标同目录以 `.<文件名>.<guid>.tmp` 创建临时文件，写入全部字节并 `Flush(flushToDisk: true)`，设置权限后通过 `File.Move(temp, destination, overwrite: true)` 替换；任何失败都会尝试删除临时文件。
- `IAtomicFileWriter.WriteAllBytes` 可接收调用方在临时授权前捕获的 `FileMetadataSnapshot`；未传入时仍由写入器现场按 `modeSourcePath` 捕获。`--force` 原地替换必须传入授权前的快照，避免把临时提升的权限写入最终文件。
- 普通另存只沿用源文件的权限位（Unix 文件模式；Windows 的只读属性）；diff 报告使用临时文件的默认权限。报告总是无 BOM 的 UTF-8 和 LF。
- 原地替换使用 `FileMetadataPreserver`：
  - macOS／Unix：权限位，尽力复制扩展属性；macOS 额外复制所有者／组、ACL、出生时间及文件 flags（flags 在替换后应用）。
  - Linux：权限位与扩展属性。
  - Windows：只读属性、创建时间与 DACL（访问控制列表；只读取并写回 DACL，不复制所有者、组、SACL 或完整性标签，且在成功替换后应用）。
- 设置权限位等主写入步骤失败会使该文件失败；所有权、xattr、ACL、出生时间等辅助项的失败会被忽略。
- Windows DACL 的捕获与恢复都是尽力而为：捕获使用 `FileInfo.GetAccessControl(AccessControlSections.Access)` 只读取 DACL；恢复时以 `SetSecurityDescriptorBinaryForm(..., AccessControlSections.Access)` 标记范围并调用 `SetAccessControl` 只写回 DACL。任何一步失败都静默跳过并保留临时文件的默认 ACL，不影响文本替换。
- mtime 不保留，按正常写入刷新。无变化时不写，因此原 inode、mtime 与全部元数据保持不动；原子替换产生新 inode，原先的硬链接仍指向旧内容。
- 写 diff 报告也使用原子写入，但不启用原地元数据保留。报告写入失败计为失败并使退出码为 1；此前已完成文件的统计仍保留。

### 10.3 权限预检与 --force 临时授权

- 预检时机与范围：`TextJobRunner` 在 `File.ReadAllBytes` 之前调用 `IFilePermissionService.Check`。所有模式都要求源文件对当前用户可读；`-i` 还要求可写。预检依据当前用户的有效访问权限，而非只看单一模式位。
  - Unix：调用 libc `access(path, R_OK/W_OK)`。该检查使用真实 UID／GID，覆盖权限位与扩展 ACL（macOS 上已用 ACL 条目实测生效）；超级用户按系统语义放行。`errno` 为 `EACCES`／`EPERM` 才判为无权限，其它错误返回“不确定”，交给真实 I/O 报错。
  - Windows：分别尝试用 `FileAccess.Read`／`FileAccess.Write` 打开文件（`FileShare.ReadWrite | FileShare.Delete`，不截断、不写入）。`UnauthorizedAccessException` 视为权限不足（覆盖 DACL 与只读属性），其它 `IOException` 视为“不确定”，交给真实 I/O 报错。
- 无 `--force` 且所缺权限存在：不读文件、不写文件，记 `[SKIP]` 并提示。缺读取权限时提示放行读取权限；仅缺原地写入权限时提示改用另存模式写入新文件或放行写权限。提示在非 `-q` 时输出；跳过计入 `Skipped`，不影响退出码。
- `--force`：只有当预检发现权限不足时才调用 `IFilePermissionService.Grant`；权限足够时 `--force` 不改变任何权限。
  - Unix：在原模式上追加 `UserRead`／`UserWrite` 位后重新探测；若当前用户不是所有者（无法 chmod）或 ACL 仍拒绝，授权失败，原模式回滚，记 `[ERR]`。
  - Windows：先尝试清除只读属性（仅原地写入需要）；若仍无法访问，向现有 DACL 追加当前用户的完全控制允许 ACE；若显式拒绝 ACE 仍阻止访问，则暂时改用只含当前用户、SYSTEM、Administrators 完全控制的受保护 DACL（原 DACL 已以二进制安全描述符备份）。任何一步失败都会恢复已做改动并记 `[ERR]`。
  - 租约（`IFilePermissionGrant`）保证在成功、提前返回（二进制、无变化、dry-run、diff）、失败或抛异常时 `Dispose` 恢复原权限。`--force` 原地替换必须在授权前调用 `FileMetadataPreserver.Capture`，并把该快照传给 `AtomicFileWriter.WriteAllBytes`：最终文件按原始模式／只读属性／DACL 生成，避免临时提升的权限留在替换后的文件上。非原地模式在 `File.ReadAllBytes` 后立即释放租约，之后沿用原始模式复制到另存目标。
- 预检与授权不改变计划阶段的路径冲突保护；`--force` 仍不允许非原地输出覆盖任一输入文件。

## 11. Unified diff

- diff 的算法、分块、上下文与 unified 文本渲染由 **DiffPlex 1.9.0** 提供：`Differ.Instance.CreateDiffs` 计算行级差异，`UnidiffRenderer`（3 行上下文）输出标准文件头、hunk 头和 `+`／`-`／空格行。
- 输入先由 `LineSplitter` 拆成 `(内容, 行尾)`，只对内容做字符转义；因此 diff 只比较行内容，不显示行尾差异。规范化本身不会改写行尾，所以这不会掩盖实际修改。
- 为避免 DiffPlex 默认 chunker 对「末尾换行后的空串」的解释与本工具的行数组语义不同，`UnifiedDiffService` 用带行数的无损编码（`行数:行1\n行2...`）包装精确行数组，再通过私有 `EncodedLineChunker` 还原；零行文本、单个空行和末尾空行都能区分。
- 文件头为 `--- a/<display>` 与 `+++ b/<display>`；`<display>` 是相对当前工作目录的路径，否则为绝对路径。
- 字符转义规则：制表符原样保留；其余属于始终删除／附着零宽集合，或 Unicode `Control`／`Format` 类别的标量，输出小写十六进制 `\uXXXX`（BMP）或 `\UXXXXXXXX`（补充平面）。普通文字、普通空白和全角字符不转义。
- 渲染结果统一规范为 LF；无差异时返回空串。stdout 仅写 diff 原始 UTF-8 字节，不经过 Spectre 的自动换行或着色；若给定报告文件，报告由 `AtomicFileWriter` 写入，stdout 为空。
- 即使所有文件都没有差异，显式给出的报告文件仍会写入并成为空文件；`-q` 不隐藏 diff 内容与最终汇总。
- diff 用于阅读与审阅，不保证能直接作为 `patch` 应用。

## 12. 终端输出、错误与统计

### 12.1 stdout 与 stderr

| 通道 | 内容 |
| --- | --- |
| stdout | 仅 unified diff 正文，以及 Spectre 生成的 `--help`／`--version`；无差异时可输出为空，其他模式下 stdout 不输出任何字节。 |
| stderr | 逐文件状态、错误、最终汇总；即使 `-q` 也保留错误和汇总。 |

逐文件状态标签包括 `[OK]`、`[SAME]`、`[SKIP]`、`[DRY]`、`[DIFF]`、`[ERR]`，标签后接一个半角空格；另存结果写 `源 -> 目标`，说明放全角括号。正常运行以 `[SUCCESS] 完成：更新 X 个，无变化 Y 个，跳过 Z 个，失败 W 个。` 结束；`--diff`／`--dry-run` 的原文首前缀去掉全角括号后以灰色半角方括号附在句末（`[diff 预览，未修改文本文件]`／`[预览模式，未写入文件]`）；成功保存报告文件时在句号前追加 `；diff 报告：<路径>`；失败 > 0 时汇总标签改用完整的 `[ERROR]`（与逐文件的 `[ERR]` 区分）。`--quiet` 只隐藏逐文件状态行，不隐藏 `[ERR]`／`[ERROR]`、汇总与 diff 正文。

`ConsoleReporter` 通过 stderr 专用的 Spectre 控制台渲染：逐文件标签按语义着色，汇总计数与 diff 报告信息强调，已存在成果物路径带下划线与 OSC 8 链接。仅当 stderr 为交互终端且未设置 `NO_COLOR`、`TERM` 不为 `dumb` 时启用颜色；重定向或禁用时输出纯文本，剥离 ANSI 后与纯文本逐字一致。动态文本经 `Markup.Escape`，一条记录固定占一个物理行（显式宽度、不自动折行）；渲染失败时降级为纯文本。完整标签词表、颜色、可见性与错误规则见 [控制台输出规范](console-output-spec.md)。

`RunSummary` 的四项计数含义：

- **更新**：另存模式实际写出（包括内容相同的副本）；原地模式实际替换；dry-run 计划写入；diff 模式内容有差异。
- **无变化**：原地模式内容相同，或 diff 模式无差异。
- **跳过**：疑似二进制，当前用户无读取权限，原地模式无写入权限，或另存目标已存在且未给 `--force`。
- **失败**：逐文件可预期错误与 diff 报告写入失败的合计。

### 12.2 错误边界与取消

- `UsageException`（参数／路径／冲突／未知编码）由命令捕获，stderr 输出 `[ERR] <消息>` 并返回 2；`Program` 的异常处理器走同一出口。
- 逐文件的 `TextProcessingException`、`IOException`、`UnauthorizedAccessException`、`SecurityException` 记为 `[ERR] <源>：<原因>` 后继续其余任务；全部任务结束后有失败则返回 1，并把汇总标签改为 `[ERROR]`。
- Spectre 的参数、命令或验证错误经异常处理器以 `[ERR] <原始消息>` 输出并返回 2；未知选项由 `UseStrictParsing()` 拒绝。`RunAsync` 返回负数时 `Program` 仍统一映射为 2。
- 未预期异常由 `CommandApp` 的异常处理器输出 `[ERR] 未预期错误：<消息>` 并返回 1；`Program` 对 Spectre 参数错误的负数返回值统一映射为 2。
- `Console.CancelKeyPress` 取消 `CancellationTokenSource` 并交给 `CommandApp.RunAsync`；取消时运行器在文件／写入边界观察令牌，临时文件由 `AtomicFileWriter` 清理。最终返回 130 并只输出一行 `已中断。`（无前导空行），不打印汇总。

## 13. 测试与验证

测试项目为 `tests/RanaTextTool.Tests/`（xUnit 2.9.3）。当前共 241 个用例，按文件组织：

| 测试文件 | 覆盖重点 |
| --- | --- |
| `TextNormalizerTests` | 全部模块示例、模块闭包、trim 不动点、零宽附着规则、对象替换字符与控制字符清理、制表符与可见替换字符保留、换行保留、行选区、替换（含连续 `%` 合并与省略号触发字符）与全角映射。 |
| `LineRangeTests` | 区间语法、负数、混合括号、并集／差集、裁剪、超大整数与空区间。 |
| `UnifiedDiffServiceTests` | DiffPlex 输出的头／hunk／上下文、空行保真、转义、随机 diff 应用回原文本、大差异回归。 |
| `TextCodecTests` | BOM 与字节序往返、UTF-8／GB18030、强制编码、二进制判断、无效字节与未知编码。 |
| `OptionMapperTests` | 默认值、模块／区间解析、冲突选项、扩展名白名单。 |
| `PlannerTests` | 自然排序、递归／过滤、默认命名、outdir 路径、覆盖保护、符号链接、硬链接与 diff 报告目标。 |
| `RunnerTests` | 另存／原地／dry-run／diff 各模式、冲突跳过、二进制、编码往返、原子写入与元数据、失败隔离、`-q`。 |
| `MetadataTests` | 非 Windows 不读取 ACL；畸形 ACL 描述符静默忽略；Windows 上验证原地替换保留 DACL（受保护标志与 ACE，非 Windows 跳过）。 |
| `PermissionTests` | 不可读文件跳过；只读文件原地替换在没有 `--force` 时跳过、有 `--force` 时更新并恢复原模式；非原地 `--force` 读取后先恢复源权限再复制；Windows 只读属性的跳过与强制替换（非 Windows 跳过）。 |
| `CliIntegrationTests` | 启动子进程验证 help／version、stdout／stderr、退出码、别名、真实 diff 输出与部分失败。 |
| `ConsoleReporterTests` | 纯文本与着色渲染结果一致、汇总标签与颜色、成果物链接、markup 转义、不折行、多行原因单行化、颜色能力检测（重定向／`NO_COLOR`／`TERM=dumb`）。 |
| `ScriptConversionTests` | 适配器 S2T／T2S、短语、标点保持、补充平面字符、非法方向；Transformer 默认仅转换、显式模块顺序、选区、行尾与跨行边界。 |
| `ConvertOptionMapperTests` | convert 方向三选一及冲突、默认不启用规范化、模块闭包、公共选项映射、normalize 的换命令提示和设置校验。 |
| `ConvertCliIntegrationTests` | 三个方向写法、convert 专用选项在 normalize 下的提示和隐藏、帮助、全部公共选项的代表用例、默认 `.converted` 及严格编码错误。 |

测试策略：纯文本规则用无 I/O 单元测试；路径、写入、元数据、权限、子进程与真实临时目录用集成测试；回归重点覆盖自然排序、硬链接保护、原子写入和无损 diff。

提交前验证：

```bash
dotnet format RanaTextTool.slnx --verify-no-changes --severity warn
dotnet test tests/RanaTextTool.Tests/RanaTextTool.Tests.csproj
dotnet build RanaTextTool.slnx -c Release
dotnet pack RanaTextTool.csproj -c Release
```

## 14. 当前实现约束

- 只识别 CRLF、LF、CR 行尾；`\v`、`\f`、U+001C–U+001E、U+0085、U+2028、U+2029 等其他分隔符不作为换行边界。
- 空白和 Unicode 类别使用当前 .NET 运行时的规则，不锁定单独的 Unicode 数据版本；补充平面字符按 `Rune` 处理。
- 默认扩展名白名单固定为 67 项；`--ext` 的输入会在目录过滤前转为小写，点文件／无扩展名文件需自行确认过滤结果。
- 整个文件读入内存；文件处理和 diff 报告累积按顺序执行。
- 平台元数据为尽力而为：不支持或无权设置的辅助项会被跳过；权限位设置失败则令该文件失败。
- 权限预检只覆盖源文件的读取权限与原地模式的写入权限；目录写权限等其它 I/O 条件不在预检范围内，失败时照旧记 `[ERR]`。Unix 上 `--force` 只能追加文件所有者的读写权限位，若当前用户不是所有者或 ACL 显式拒绝，授权失败并记 `[ERR]`；Windows 上 `--force` 会临时修改 DACL 与只读属性，结束后恢复。
- 权限跳过与二进制跳过一样计入“跳过”，不属于失败；没有任何失败时退出码仍为 0。`--force` 不会越过非原地模式“输出不得覆盖输入文件”的保护。
- Windows ACL 仅指文件 DACL：不复制所有者、组、SACL 与完整性标签；DACL 在原子替换完成后应用，任何失败都被静默忽略并保留新文件的默认 ACL。
- DiffPlex 的 hunk 头部会显式包含行数（如 `@@ -1,1 +1,2 @@`）；该格式属于 unified diff，阅读用输出不承诺可直接用于 `patch`。
- 项目使用 `RanaTextTool.slnx` 解决方案组织主工程与测试工程；构建、测试和打包针对具体 `.csproj` 或解决方案执行。
- 简繁转换固定使用 OpenccNetLib 1.8.0 的通用 `s2t`／`t2s`，不做自动方向检测、地区用语变体、标点转换或自定义词典；两个方向都不保证可逆。结果按单行匹配，不跨行组成短语。
- `convert` 未显式传 `--module` 时不做规范化（`NormalizationModules.None`）；显式传入时沿用 normalize 的模块闭包并在简繁转换前执行。
- `--s2t`、`--t2s`、`--to` 只在 `convert` 中可用；`normalize` 以隐藏字段接收它们并返回带换命令提示的退出码 2。`convert` 的默认另存后缀是 `.converted`。

---

## 15. 本地简繁转换

2.7.0 实现了一个独立动词命令 `convert`。它把「简繁转换」限定为汉字书写系统转换，不做语言翻译，也不做字符集／编码转换。目录扫描、行区间、编码、权限、diff、dry-run、原子写入和元数据保留与 `normalize` 共用；区别集中在转换方向、默认输出后缀和可选的规范化预处理。

### 15.1 命令契约与范围

```text
RanaTextTool convert <INPUT...> (--to <simplified|traditional> | --s2t | --t2s) [options]
```

转换方向必须显式指定，三种写法三选一：

| 写法 | 转换方向 | 领域枚举 | OpenccNetLib 调用 |
| --- | --- | --- | --- |
| `--s2t` | 简体 → 繁体 | `SimplifiedToTraditional` | `S2T(content, punctuation: false)` |
| `--t2s` | 繁体 → 简体 | `TraditionalToSimplified` | `T2S(content, punctuation: false)` |
| `--to traditional` | 简体 → 繁体 | `SimplifiedToTraditional` | `S2T(content, punctuation: false)` |
| `--to simplified` | 繁体 → 简体 | `TraditionalToSimplified` | `T2S(content, punctuation: false)` |

- `--to` 只接受 `simplified` 或 `traditional`，忽略大小写和首尾空白，也接受 `--to=simplified`。三类方向选项只能指定一个；缺少、冲突或 `--to` 值非法时都是用法错误 2，在扫描、读取或写入前失败。
- 不自动检测原文是简体还是繁体，也不根据文件名、编码或内容猜测方向。已经是目标字形或不参与映射的文字原样通过；两个方向都不是严格的逆运算，不能承诺往返恢复原文。
- `--s2t`、`--t2s` 与 `--to` 是 `convert` 专用选项。`NormalizeSettings` 以不进入帮助的字段接收它们，`GetConvertOnlyOptionError()` 在验证／映射阶段拒绝，stderr 给出「是 convert 命令专用选项；请更换为 convert 命令」以及对应命令示例，返回 2 且不产生任何文件。`normalize --help` 不显示这三个选项。
- 只用通用 `s2t`／`t2s` 配置；不提供台湾／香港用语或异体字变体、标点转换、自定义词库、自动识别或双向切换。也不新增 Unicode 归一化（NFC／NFKC 等）。
- 统一传 `punctuation: false`。引号、句读等不以标点模式改写，例如 `“汉字”转换。` 得到 `“漢字”轉換。`；非中文文字原样通过。

示例：

```text
RanaTextTool convert note.txt --s2t
RanaTextTool convert ./docs -r --t2s --outdir ./simplified
RanaTextTool convert article.md --to traditional --include "(10, 20)" --diff
RanaTextTool convert ./book -r --to traditional --module trim,replace --in-place
```

### 15.2 库、版本与 API 选型

调研日期为 2026-12-21，比较当时 NuGet 上的稳定版。评估标准按优先级为：运行时完全本地、与 `.NET 10` 兼容、有短语级上下文而非只做逐字映射、许可和分发清晰、安装为 .NET tool 后不依赖当前目录中的字典文件。

**采用 `OpenccNetLib` 1.8.0，精确锁定该版本。** 它是受 OpenCC 启发的独立 .NET 实现，提供 OpenCC 的标准配置与最长匹配的词典分段转换。NuGet 包同时带 `net9.0` 和 `netstandard2.0` 资产，`net10.0` 项目选择前者。`RanaTextTool.csproj` 中的依赖为：

```xml
<PackageReference Include="OpenccNetLib" Version="1.8.0" ExcludeAssets="contentFiles" />
```

- 自 1.7.0 起默认转换所需词典内嵌在程序集中（资源 `OpenccNetLib.Resources.dictionary_maxlength.zstd`，由库内 Zstandard 实现解压），运行时不需要网络，也不需要附带 `dicts/` 文本文件。`ExcludeAssets="contentFiles"` 避免复制一套重复的原始词库；排除 content files 后转换仍成功。
- `net9.0` 资产的两个传递依赖是 `System.Formats.Cbor` 8.0.2 和 `ZstdSharp.Port` 0.9.1（均为 MIT），都是托管程序集，没有每平台原生二进制。
- OpenccNetLib 代码为 MIT；随库内嵌的 OpenCC 词库按 Apache-2.0 分发。仓库的 [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) 包含 MIT 与 Apache-2.0 全文并随 tool 包分发。
- 转换测试实跑验证了 S2T／T2S、短语语境（如「头发／发现／理发店／发财」→「頭髮／發現／理髮店／發財」）、补充平面汉字（`𬴂马` → `騑馬`，`驂騑` → `骖𬴂`）和关闭标点转换。

库只由 `Services/OpenCcScriptConverter.cs` 引用，领域层不暴露 `OpenccNetLib` 类型。适配器持有两个 `Lazy<Opencc>`，在首次转换时创建已冻结、只读的实例：

```csharp
private readonly Lazy<Opencc> _s2t = new(() => new Opencc(OpenccConfig.S2T, isFrozen: true));
private readonly Lazy<Opencc> _t2s = new(() => new Opencc(OpenccConfig.T2S, isFrozen: true));
// 按 ScriptDirection 选择：
_s2t.Value.S2T(content, punctuation: false);
_t2s.Value.T2S(content, punctuation: false);
```

API 的取舍是硬约束：

- 使用强类型枚举和冻结实例，不使用接受字符串的构造函数，也不在共享实例上调用 `SetConfig`／给 `Config` 赋值。库对无效枚举或无效配置名称会回退到 `s2t`，这种回退不能成为用户的静默错误；`ScriptDirectionOptions.TryResolve` 已先行拒绝非法用户输入。
- 调用方向专用的 `S2T`／`T2S`。**不调用通用的 `Opencc.Convert(string)`**：1.8.0 的实现会捕获转换异常并把诊断文本作为「转换结果」字符串返回；方向专用方法把异常交给调用方。适配器再把非 `OutOfMemoryException` 异常包装成 `TextProcessingException`，使运行器记 `[ERR]`、继续其他文件并最终返回 1。
- 不使用 `St`／`Ts`：它们只按单字映射，会丢掉依赖上下文的短语判断。
- 不使用 `UseCustomDictionary`、`UseDictionaryFromPath`、`UseDictionaryFromJsonString` 等全局或路径入口。只使用程序集内的固定词典，不依赖其他调用方、当前目录或外部文件。
- 标点和换行不属于转换目标；转换器只接收单行内容。`TextTransformer` 和适配器都会直接跳过空行。

候选结论（同一天查询）：

| 候选 | 形态与维护情况 | 结论 |
| --- | --- | --- |
| `OpenccNetLib` 1.8.0（2026-12-11） | `net9.0`／`netstandard2.0`，内置词典，有 `.NET 9+` 优化路径；代码 MIT，词库 Apache-2.0 | **采用**。 |
| `OpenCC` 0.1.6（doggy8088，2026-12-18） | 纯 C#、零直接依赖、`netstandard2.0`；`OpenCC.Converter(from, to)` 返回 `Func<string,string>`，MIT | 可选备选；当时仍是 0.x 新项目，没有 `.NET 9+` 专用资产，README／NuGet 许可区只声明 MIT 而未单列词库授权来源。 |
| `OpenCCNET` 1.1.0（CosineG，2025-11-15） | `netstandard2.0`，Apache-2.0，依赖 `jieba.NET`；约 18 MB 的词典与分词资源要复制到输出，使用前须调用 `ZhConverter.Initialize` 并定位文件 | 不优先：工具安装后多一类路径／工作目录失败面，包体和初始化开销也更重。 |
| `ChineseConverter` 1.0.0（2013） | 只有 `net20` 资产，长期无新版本 | 不适用 `.NET 10` 跨平台目标。 |
| 官方 OpenCC 的 C++ 库 | 词库来源权威，但要么 P/Invoke 原生库，要么启动外部 CLI | 需要为每个 RID 分发原生二进制并处理进程编码／转义；托管库已覆盖范围。 |

### 15.3 纳入现有处理流程

I/O 与安全边界不重写。两个命令经同一套设置基类、映射器和运行器进入原有文件作业流程：

```text
ConvertCommand + ConvertSettings
  -> OptionMapper：方向 + 显式规范化模块 + 全部公共选项 -> TextJobRequest
  -> IJobPlanner：路径解析、扫描、输出映射、冲突保护
  -> ITextJobRunner：预检 → 读字节 → 二进制判断 → 解码 → ITextTransformer
       -> TextNormalizer.NormalizeLine（TextTransformPlan.Modules 决定是否实际改动）
       -> IScriptConverter.ConvertLine（ScriptConversion 有值时才运行）
  -> 原有 changed/diff/dry-run/编码/原子写入流程 → RunSummary
```

落地后的职责：

| 类型 | 职责 |
| --- | --- |
| `TextJobSettings : CommandSettings`（抽象基类） | 承载两个命令共用的全部选项及公共互斥校验。`NormalizeSettings` 与 `ConvertSettings` 继承它。 |
| `NormalizeSettings` | 只额外绑定隐藏的 `--to`／`--s2t`／`--t2s` 用于报出换命令提示；`Validate()` 先于公共校验拒绝它们。 |
| `ConvertSettings` | 增加可见的 `--to`／`--s2t`／`--t2s`，以 `ScriptDirectionOptions.TryResolve` 校验三选一。 |
| `TextJobRequest` | 原 `NormalizationRequest` 重命名而来；保留路径、选区、编码、模式等公共字段，并含 `TextJobKind Kind` 和 `TextTransformPlan Transform`。 |
| `TextTransformPlan` | `NormalizationModules Modules` + `ScriptDirection? ScriptConversion`。normalize 的该值为 `null`；convert 必须非空。 |
| `ITextTransformer`／`TextTransformer` | 唯一负责拆行、解析原行号选区、逐行调用规范化与转换、原样输出未选中行和行尾。 |
| `ITextNormalizer`／`TextNormalizer` | 单行内容职责：按旧顺序执行 trim → fwidth → replace；规则本身和 `TextSemantics` 不改。 |
| `IScriptConverter`／`OpenCcScriptConverter` | `ConvertLine(string content, ScriptDirection direction)`；封装 15.2 的冻结实例、内嵌词典和异常边界。 |
| `ITextJobRunner`／`TextJobRunner` | 原 `NormalizationRunner` 重命名而来并改收 `TextJobRequest`；其余保护顺序不重做。 |

选区只在 `TextTransformer` 解析一次：先按原始文件拆行并 `LineSelection.Resolve`，对选中行先做规范化，再做转换；未选中行的内容和行尾原样追加。转换逐行进行，因此不会把上一行末尾和下一行开头拼成一个短语，也不会增加或删除换行。行选择按转换前的原始行号确定。

`normalize` 映射为 `TextTransformPlan(modules, null)`，默认值仍是全部模块，执行顺序和输出不变；`convert` 映射为非空 `ScriptDirection`，默认模块为 `NormalizationModules.None`。`JobPlanner` 依据 `Kind` 选择默认另存后缀：normalize 仍为 `.normalized`，convert 为 `.converted`（`note.txt` → `note.converted.txt`）。`PathNaming.GetDefaultOutputPath` 接收后缀参数，不改扩展名拆分规则；`--output`、`--outdir` 和 `--in-place` 的映射规则不变。

### 15.4 所有公共选项在 convert 上的语义

所有公共选项都经共享基类和共享映射器进入同一个 `TextJobRequest`／`TextJobRunner`，`convert` 不另走写盘流程，也不静默忽略选项。除方向选项外，既有选项中唯一随命令变化的是 `--module` 的默认值。

| 选项 | 对 `convert` 的效果 |
| --- | --- |
| `INPUT...` | 与 normalize 相同的多输入展开、去重和顺序；显式文件不受扩展名过滤。 |
| `-i, --in-place` | 仍有变化才原子替换，权限、元数据和无变化不写盘的保证不变。 |
| `-o, --output PATH` | 仍只允许一个非目录输入，与 `--outdir`、`--in-place` 的互斥规则不变。 |
| `--outdir DIR` | 仍保留目录内相对路径并沿用原名；不自动加 `.converted`。 |
| `-r, --recursive` | 同一递归扫描、自然排序、跳过隐藏项和符号链接。 |
| `--ext LIST` | 同一目录扫描扩展名白名单；与 `--all-files` 互斥。 |
| `--all-files` | 同一规则取消扩展名限制，仍做二进制判断。 |
| `-m, --module, --modules LIST` | 显式启用规范化预处理，见下；别名、重复、中文逗号和模块闭包全部复用。 |
| `--include RANGE`（别名 `--include-lines`、`--lines-include`） | 按原始行号只选这些行；选中的行才做规范化和转换，可重复取并集。 |
| `--exclude RANGE`（别名 `--exclude-lines`、`--lines-exclude`） | 同样按原始行号排除，排除优先；被排除的行连规范化也不执行。 |
| `--decode ENC`／`--encode ENC` | 与 normalize 共用相同的独立选择规则：仅 `--decode` 时也用于输出，仅 `--encode` 时输入仍自动识别，都不传时尽量保持原编码。转换后字符不在输出编码中时严格失败，记 `[ERR]`、退出码 1，不替换成 `?`。 |
| `--force` | 同一覆盖保护与临时授权／恢复规则；不越过非原地输出不得覆盖输入的限制。 |
| `--dry-run` | 仍实际解码并计算转换结果来判断是否有变化，只打印 `[DRY]`，不编码、不检查写回编码、不写文件。 |
| `--diff` | 比较原文本和经过「可选规范化 + 转换」后的最终文本；仍只读、只写 unified diff，文本无差异记 `[SAME]`。 |
| `--diff-output`／`--diff-out PATH` | 自动启用 diff，报告保存、`-` 写 stdout、冲突和原子写入不变。 |
| `-q, --quiet` | 仍隐藏逐文件进度，不隐藏错误、diff 正文与汇总。 |
| `--s2t`、`--t2s`、`--to SCRIPT` | 新方向选项，三者必须且只能指定一个；在 `normalize` 下返回 2 并提示更换为 `convert`。 |
| `--help`／`--version` | 全局行为不变；`convert --help` 列出公共选项和三个方向选项，`normalize --help` 隐藏它们。 |

`--module` 在 `convert` 上是可选的前置清理，而不是转换方向的开关：

- `normalize` 不传 `--module` 仍是全部模块；传了则取所列模块及其隐含闭包。
- `convert` 不传 `--module` 时 `Modules` 为 `None`，只做简繁转换；用户一旦显式传入，就按与 normalize 完全相同的模块闭包在转换之前执行。例如 `--module trim_start` 先删行首空白（并按旧规则隐含清理全行零宽字符），再转字形；`--module all` 表示五个既有规范化开关全部启用后仍执行转换。转换本身始终执行，不是 `--module` 的一项。
- 因此 `convert note.txt --s2t` 的默认结果只改变可映射的汉字，不会顺手裁空白或改符号。共享解析器 `NormalizationModules.FromOptionGroups` 的 `defaultWhenEmpty` 参数使 normalize 取 `All`、convert 取 `None`；显式传入空模块名仍是用法错误 2。

一行内顺序固定为**既有规范化顺序（trim → fwidth → replace）→ 简繁转换**，与选项书写顺序无关。先做清理再转换，可让行首尾空白或零宽字符不再干扰词典匹配；转换结果不再经过规范化。无模块时没有第一阶段。这些行为由共享的 `TextTransformer` 产生，`ConvertCommand` 没有另写写入循环。

### 15.5 错误、确定性与本地性

- 方向选项的合法性由 `ScriptDirectionOptions` 在任何库调用前检查；映射器把结果变为领域枚举，绝不把用户字符串交给 OpenCC 的字符串配置入口。
- 转换发生在内存中的已解码字符串上，不启动进程、不访问网络、不调用系统语言服务。词典来自程序集内嵌资源，不依赖当前工作目录或 `dicts/`。转换器以 `Lazy<Opencc>` 延迟创建；normalize、帮助和版本不构造转换器，也不初始化词典。
- 转换本身不改变编码器、BOM、行尾或 diff 规则，也不新增 Unicode 归一化；不调用库的兼容字归一化辅助 API。
- 逐行转换异常被包装为 `TextProcessingException`（保留内部异常），运行器记 `[ERR]` 后继续下一个文件，最终退出码 1；参数／方向错误是 2，取消仍是 130。写回编码不能表示结果时沿用现有严格错误路径。
- 两个方向的转换器都是冻结、只读实例，不调用 `SetConfig`，不依赖或修改全局自定义词典；当前运行器仍按顺序逐文件执行。
- 2.7.0 的实际验证包括：适配器转换和短语语境、补充平面字符、标点保持、空行、非法方向；Transformer 的默认不规范化、显式模块顺序、选区、行尾保留和跨行不匹配短语；CLI 的三个方向写法、缺失／冲突／非法方向、normalize 的换命令提示和帮助、默认 `.converted`、全部公共选项的代表用例、UTF-16 编码成功和 Big5 严格写回失败不改文件。

### 15.6 实现与验证

已按以下顺序落地：加固定版本依赖、`ScriptDirection` 与适配器；抽出 `TextJobSettings`／`TextJobRequest` 并把逐行循环收敛到 `TextTransformer`，保持 normalize 回归通过；新增 `ConvertSettings`、`ConvertCommand` 与 DI 注册；加入方向选项和公共选项的单元／CLI 测试；补齐第三方许可和随包声明。

新增测试文件为：

- `ScriptConversionTests`：S2T／T2S 双向、短语、标点保持、补充平面字符、非法方向、默认仅转换、显式模块顺序、行选区、行尾与跨行边界、空行不调用转换器。
- `ConvertOptionMapperTests`：无方向／冲突／非法值、默认无可选规范化、模块闭包、三个方向写法、公共选项映射、convert 专用选项在 normalize 下的拒绝，以及设置校验。
- `ConvertCliIntegrationTests`：默认另存与版本化帮助、三种方向写法、normalize 错误提示、隐藏选项、可选 `--module`、`--include`／`--exclude`、diff／报告、dry-run／quiet、`-o`／`--force`／`--outdir`／递归／扩展名／`--all-files`、多输入和编码严格错误。

原 135 个测试全部保留并通过，扩展后测试总数为 172；`normalize` 的默认模块、默认后缀、帮助与输出保持不变。实现后的提交前验证命令仍见第 13 节。

### 15.7 调研来源

以下资料与 NuGet 元数据于 2026-12-21 核对：

- [OpenccNetLib 1.8.0（NuGet）](https://www.nuget.org/packages/OpenccNetLib/1.8.0)与[固定提交的源码／README](https://github.com/laisuk/OpenccNet/tree/1b1e5da92a26056aefd751935b7d7568ddd70bad)：配置表、内嵌词典、`net9.0`／`netstandard2.0` 资产与依赖。
- [OpenccNetLib 1.8.0 的 `Opencc.cs`](https://github.com/laisuk/OpenccNet/blob/1b1e5da92a26056aefd751935b7d7568ddd70bad/OpenccNetLib/Opencc.cs#L2118-L2186)：通用 `Convert` 捕获异常并返回诊断文本；`S2T`／`T2S` 直接调用转换计划。
- [OpenccNetLib 的 MIT LICENSE](https://github.com/laisuk/OpenccNet/blob/1b1e5da92a26056aefd751935b7d7568ddd70bad/OpenccNetLib/LICENSE)与[词库的 Apache-2.0 LICENSE.txt](https://github.com/laisuk/OpenccNet/blob/1b1e5da92a26056aefd751935b7d7568ddd70bad/OpenccNetLib/dicts/LICENSE.txt)。
- 备选：[OpenCC 0.1.6](https://www.nuget.org/packages/OpenCC/0.1.6)、[OpenCC.NET／OpenCCNET 1.1.0](https://www.nuget.org/packages/OpenCCNET/1.1.0)、[ChineseConverter 1.0.0](https://www.nuget.org/packages/ChineseConverter/1.0.0)，以及[原版 OpenCC](https://github.com/BYVoid/OpenCC)。

---

## 16. 运行前备份与 fuck 恢复（2.11.0）

2.11.0 新增系统临时目录中的单恢复点和独立动词命令 `fuck`。完整行为、存储记录与验收约束在 [fuck 命令设计](fuck-command-design.md)，本节只记录它与原架构的接缝。备份根迁移到本地应用数据目录、环境变量覆盖和 `--status` 路径显示自 v2.13.0 实现，见该设计第 6 节和本文第 18 节；下文所述系统临时目录属于 2.11.0 的实现。

- `RecoveryService` 按当前用户隔离的系统临时目录保存 `recovery.json`、前像载荷和恢复清理记录，并用跨进程独占锁串行化写入与恢复。候选前像先写满，再以原子替换发布清单；清单包含原调用、提交时间、受影响条目、存在性／字节／摘要及尽力元数据。
- 只有首次实际写入前才把候选恢复点替换为当前点并持久化改动意图；`fuck` 自身不替换恢复点。下一次真正写入的运行会替换上一次恢复点，无写入、普通预览、状态、恢复本身都不替换。
- `TextJobRunner` 在写盘前调用 `IRunBackupSession.RecordMutation`；`AtomicFileWriter` 通过可选 `IAtomicWriteObserver` 登记临时文件所有权。没有注入恢复服务的既有单元测试调用保持原行为。
- `FuckCommand` 只接受 `--status`、`--dry-run` 和 `--help`；`Program` 在进入解析器前拒绝带值的布尔选项和短别名。恢复器按原绝对路径重建缺失目录，恢复普通文件与符号链接，尽力还原已捕获元数据，删除本次新建的文件、空目录和身份匹配的已登记临时文件，并在任一操作失败后继续其他独立条目。
- 2.11.0 新增 27 个恢复相关测试，总数 223；测试覆盖范围见设计稿第 8 节与 `tests/RanaTextTool.Tests/RecoveryTests.cs`、`RecoveryCliIntegrationTests.cs`。

---

## 17. trim 不可视字符扩展（2.12.0）

2.12.0 保持 trim 模块名、开关与执行顺序不变，只扩充 `trim_zw` 的固定删除名册：新增对象替换字符 U+FFFC 等不可见格式控制字符，以及除制表符和换行符之外的 C0／DEL／C1 控制字符。实现位于 `Utils/TextSemantics.cs` 的 `InvisibleDeleteRanges`；附着型零宽字符规则不变。

- 制表符 U+0009 在行内原样保留，仅在 `trim_start`／`trim_end` 裁剪行首尾时按空白处理；CR／LF 仍由拆行处理，不进入行内容。
- 普通 Unicode 空白、替换字符 U+FFFD 等可见字符不删除，行内空白仍只受行首尾裁剪影响。
- 2.12.0 新增 2 个测试，总数为 225；测试覆盖对象替换字符、控制字符、制表符与可见替换字符保留以及垂直制表符清理。
- 文档补充完整码点与字符名称表及 Microsoft Learn 空白字符文档链接，见 [README 的 trim 清理字符清单](../README.md#trim-清理字符清单)。

---

## 18. 备份根迁移与状态路径显示（2.13.0）

2.13.0 将单恢复点从系统临时目录迁移到当前用户的持久备份目录，并让 `fuck --status` 先显示实际备份路径。完整行为契约见 [fuck 命令设计](fuck-command-design.md) 第 2.1、6、8 节。

- 新增 `RecoveryRootResolver`：非空环境变量 `RANATEXTTOOL_BACKUP_ROOT` 优先并直接作为根（必须是绝对路径）；否则使用 `LocalApplicationData/RanaTextTool`；仅当 `LocalApplicationData` 无法解析出可用绝对路径时才回退到 `UserProfile/.RanaTextTool`。无效的覆盖值或其他根错误直接报错，不静默换根；所有根沿用原有权限、所有者与符号链接校验。
- `RecoveryService` 在首次使用时解析并缓存备份根，不涉及备份的预览等调用不会触发解析。`GetStatus` 读取恢复点并把实际路径放入 `RecoveryStatusResult.BackupPath`；`fuck --status` 在尚无备份、恢复点损坏或锁占用时也先输出路径。恢复入口把根解析错误作为受控失败返回。
- 2.13.0 新增 12 个存储迁移相关测试，总数 237；覆盖环境变量优先级、默认目录、仅在解析失败时回退、无效覆盖值不回退、无可用位置报错、状态结果路径、`--status` 路径行及帮助文案。CLI 子进程测试统一用 `RANATEXTTOOL_BACKUP_ROOT` 指向测试临时目录。
- README、控制台输出规范 1.4、`fuck` 帮助文案与本设计同步更新；旧系统临时目录中的备份不自动读取或迁移，用户可按 README 手动移动。

---

## 19. 全角点省略号规则（2.14.0）

2.14.0 扩展 `replace` 模块的省略号规则：除半角点（`.`）和中文句号（`。`）外，全角点（`．`，U+FF0E）也作为触发字符；三者任意混合且连续两个及以上时整体替换为 `……`。单个 `．` 与已有省略号保持不变，序列仍不跨行。新增 2 个 `replace` 测试，总数 239；同步更新 README 与本节。

---

## 20. 逗号与间隔号省略号规则（2.15.0）

2.15.0 扩展 `replace` 模块的省略号规则：在 `.`、`。`、`．` 之外，半角逗号（`,`，U+002C）、全角逗号（`，`，U+FF0C）与间隔号（`·`，U+00B7）也作为触发字符；六种字符任意混合且连续两个及以上时整体替换为 `……`。单个 `,`、`，`、`·` 与已有省略号保持不变，序列仍不跨行。新增 2 个 `replace` 测试，总数 241；同步更新 README 与本节。

---

## 21. 依赖升级（2.16.0）

2.16.0 仅升级依赖并同步锁文件：运行时依赖 `Spectre.Console` 与 `Spectre.Console.Cli` 升级到 0.58.0，`Microsoft.Extensions.DependencyInjection` 升级到 11.0.1；测试依赖 `coverlet.collector` 升级到 10.1.1、`Microsoft.NET.Test.Sdk` 升级到 18.13.0、`xunit.runner.visualstudio` 升级到 4.0.2。行为与 2.15.0 保持一致，当前测试总数为 242。

---

## 22. 代码风格强制（2.16.1）

2.16.1 引入仓库级代码风格强制：根目录 `.editorconfig` 定义 C# 风格规则（命名、`var`、表达式主体、集合表达式等），`Directory.Build.props` 设置 `EnforceCodeStyleInBuild=true`，使构建期报告 IDE 代码风格诊断；CI 以 `-p:TreatWarningsAsErrors=true` 将警告视为错误，并在 Windows 与 Linux 上运行 `dotnet format RanaTextTool.slnx --no-restore --verify-no-changes --severity warn`；`.gitattributes` 固定 `*.cs` 为 LF。本次仅代码风格与构建／CI 配置调整，行为不变，当前测试总数为 242。

---

## 23. 更严格的代码分析规则（2.16.2）

2.16.2 在 `.editorconfig` 中启用 IDE0005、SYSLIB1054、IDE0330、CA1507、CA1508、CA1510–CA1513、CA1517 与 CA2101 等规则，并修复现有代码中的全部违规：

- 4 个文件中的 23 个 `DllImport` 全部迁移为 `LibraryImport`（涉及的类型或方法改为 `partial`，测试工程启用 `AllowUnsafeBlocks`）；libc 字符串参数显式使用 UTF-8 封送，Windows `CreateHardLinkW` 使用 UTF-16 封送；`PathIdentity` 用私有 `FileTime` 结构替换 `ComTypes.FILETIME` 以保持 `BY_HANDLE_FILE_INFORMATION` 的 52 字节布局。
- 清理 8 处未使用的 using；`fuck --status` 中错误已在前文处理，剩余分支的死代码条件改为固定提示“恢复点不可用：未知原因”，行为不变。
- `Directory.Build.props` 设置 `GenerateDocumentationFile=true` 以便构建期报告 IDE0005，并通过 `NoWarn CS1591` 抑制不需要的 XML 注释缺失警告。
- 当前测试总数为 242，行为与 2.16.1 保持一致。
