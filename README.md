# RanaTextTool

RanaTextTool 是一个基于 .NET 10 的批量文本规范化与本地简繁转换命令行工具，适合在把文稿导入排版、字幕或语料库前批量统一格式。

## 功能概览

- 默认启用全部规则：清理行首／行尾空白与行内不可视字符（零宽／格式控制、对象替换字符 U+FFFC、除制表符与换行符外的 C0／DEL／C1 控制字符）、全角拉丁字母和数字转半角、`~ * # _ $` 转全角、连续标点（`.`、`。`、`．`、`,`、`，`、`·`）合并为省略号、连续两个及以上的 `%` 合并为单个 `%`。
- 支持完全本地的简体／繁体转换：`convert` 通过 `--to`、`--s2t` 或 `--t2s` 指定方向；词典内嵌，不访问网络。
- 按行工作，未选中的行完全保持原样；默认保留文件编码、BOM、字节序与原有行尾，也可分别指定解码和输出编码。
- `normalize` 默认另存为 `<文件名>.normalized<扩展名>`，`convert` 默认另存为 `<文件名>.converted<扩展名>`，不覆盖原文件；`--in-place` 才原地替换。
- 读取前按当前用户的实际权限做预检（权限位、ACL、Windows 只读属性）；`--in-place` 还要求源文件可写。权限不足默认跳过并提示，只有 `--force` 会临时授权并在结束后恢复原权限。
- `--in-place` 原子替换并尽力保留原文件元数据；Windows 上额外复制 DACL（访问控制列表）。
- `normalize`／`convert` 在首次真正改动文件前，把本次将受影响文件的备份保存在当前用户的本地应用数据目录；`fuck` 可把最近一次运行改动的文件恢复到原位置，并撤除本次新建的文件和空目录。备份跨重启保留，实际路径见 `fuck --status`。
- 支持目录递归、自然排序、行区间、只读 diff 预览、`--dry-run`、解码／编码分别覆盖、输出冲突保护与原子写入。
- 目录扫描中的文件名和子目录名按自然顺序排序，例如 `file2` 在 `file10` 前；多个输入根保持命令行顺序。
- 使用 DiffPlex 1.9.0 进行行级差异计算与 unified diff 渲染，支持 `--diff-output` 报告。

## 命令

```text
RanaTextTool normalize <INPUT...> [选项]
RanaTextTool convert <INPUT...> (--to <simplified|traditional> | --s2t | --t2s) [选项]
RanaTextTool fuck [--status] [--dry-run]
```

下表列出 `normalize` 与 `convert` 共用的文件作业选项；`convert` 另外必须指定一个转换方向，见[简繁转换](#简繁转换convert)，`fuck` 的选项见[运行前备份与恢复](#运行前备份与恢复fuck)。

| 命令／参数 | 参数 | 说明 |
| --- | --- | --- |
| `normalize`／`convert` | `<INPUT...>` | 输入文件或目录；可一次指定多个。 |
| | `-i`, `--in-place` | 原地覆盖源文件；原子替换并尽力保留元数据。源文件需可读可写，不可写时默认跳过。 |
| | `-o`, `--output <PATH>` | 指定输出文件，仅用于单个文件输入；与 `--outdir` 互斥。 |
| | `--outdir <DIR>` | 批量输出目录，保留目录内相对路径；与 `--output` 互斥。 |
| | `-r`, `--recursive` | 递归扫描子目录。 |
| | `--ext <LIST>` | 目录扫描扩展名白名单，逗号分隔，如 `.txt,.md`。 |
| | `--all-files` | 目录扫描不限扩展名；仍会跳过隐藏项、符号链接与疑似二进制文件。 |
| | `-m`, `--module`, `--modules <LIST>` | 启用指定规范化模块，可重复、可逗号分隔、接受中文逗号；`normalize` 默认全部，`convert` 未指定时不做规范化、只转换简繁。 |
| | `--include RANGE` | 只处理 RANGE 内的行；别名 `--include-lines`、`--lines-include`；可重复。 |
| | `--exclude RANGE` | 跳过 RANGE 内的行；别名 `--exclude-lines`、`--lines-exclude`；可重复，排除优先。 |
| | `--decode <ENC>` | 强制输入解码编码；设置后不再自动识别，也不再做二进制检测。未指定 `--encode` 时，该编码也用于输出。 |
| | `--encode <ENC>` | 强制输出编码；不影响输入自动识别与二进制检测。未指定时沿用输入编码。 |
| | `--force` | 允许覆盖已存在的另存目标或 diff 报告；允许临时调整读写权限以处理权限不足的文件（结束后恢复原权限）；不能覆盖任何输入文件（包括硬链接）。 |
| | `--dry-run` | 只显示将修改的文件，不输出 diff、不写文件；不检查写回编码。 |
| | `--diff` | 只读预览，只输出 unified diff；不修改或新建任何文本文件。 |
| | `--diff-output`, `--diff-out <PATH>` | 保存 diff 报告，自动启用 `--diff`；`-` 表示写 stdout。 |
| | `-q`, `--quiet` | 不打印逐文件状态，但保留错误、diff 正文和最终汇总。 |
| | `--version` | 显示版本（当前为 2.16.2）。 |

短选项可合并写出，也可用 `--option=value` 形式。`--diff-output -` 与 `--diff-output=-` 等价。

### 简繁转换（`convert`）

`convert` 的方向必须显式指定，以下三种写法三选一：

| 选项 | 转换方向 |
| --- | --- |
| `--s2t` | 简体 → 繁体 |
| `--t2s` | 繁体 → 简体 |
| `--to simplified` | 繁体 → 简体 |
| `--to traditional` | 简体 → 繁体 |

- `--to` 接受 `simplified` 或 `traditional`（忽略大小写和首尾空白），也可写成 `--to=simplified`；它与 `--s2t`、`--t2s` 互斥。缺少方向或同时给出多个方向是用法错误 2。
- `--s2t`、`--t2s`、`--to` 是 `convert` 专用选项；在 `normalize` 下传入时返回 2，并提示更换为 `convert` 命令。`normalize --help` 不显示这些选项。
- 默认只转换汉字书写系统：不自动检测方向、不翻译、不改标点、不做地区用语变体转换。原文中的非中文文字、空白、标点和已是目标字形的文字原样保留；简繁转换不保证可逆。
- 使用 OpenccNetLib 1.8.0，词典内嵌在程序集中，完全在本地处理，不启动外部进程、不访问网络、不依赖当前目录中的词典文件。
- `convert` 接受上表全部公共选项。`--module` 在 `convert` 中表示可选的前置规范化：不传时只做简繁转换；显式传入时按既有模块闭包和固定顺序 trim → fwidth → replace 处理后，再执行简繁转换。`--include`／`--exclude` 的行号和未选中行语义不变，逐行转换不跨行匹配短语。
- 默认只转换选中行，保留原行尾并沿用输入编码；可用 `--decode`／`--encode` 分别指定输入和输出编码。若结果字符不在目标编码中，严格编码失败并记 `[ERR]`。

### 运行前备份与恢复（`fuck`）

> v2.13.0 起，备份改存当前用户的本地应用数据目录并跨重启保留；升级不会自动读取或迁移旧版本位于系统临时目录的备份，取舍与手动迁移方法见下文。

`normalize` 和 `convert` 会保留**最近一次真正写入**的备份，供 `fuck` 撤销该次运行的文件改动：

- 备份根按以下顺序确定：
  1. 设置非空环境变量 `RANATEXTTOOL_BACKUP_ROOT` 时，直接把它作为备份根；其值必须是绝对目录路径，工具不再自动附加 `RanaTextTool` 子目录。相对路径等无效值会报错，不自动回退。
  2. 否则使用 .NET `LocalApplicationData` 下的 `RanaTextTool`：Windows 通常为 `%LOCALAPPDATA%\RanaTextTool`，macOS 为 `~/Library/Application Support/RanaTextTool`，Linux 为 `~/.local/share/RanaTextTool`（以 .NET 实际返回值为准）。
  3. 仅当 `LocalApplicationData` 无法解析出可用的绝对路径时，才回退到当前用户主目录下的 `~/.RanaTextTool`（Windows 为 `C:\Users\<用户>\.RanaTextTool`）。默认目录已经解析出来但创建失败、不可写，或权限、所有者、符号链接校验不通过时，直接报错，不自动回退。

  所有候选位置都应用同样的当前用户访问限制和安全校验。`fuck --status` 会显示实际使用的备份路径；即使尚无备份也会显示路径。备份位置不能用命令行选项更改。
- 原地运行备份原文件；非原地运行备份将被覆盖的旧目标；原本不存在的目标、新建的父目录和原子写入临时文件会记录为“运行前不存在／本次拥有”，恢复时相应地删除或清理。`--diff-output` 的磁盘报告也在备份范围内。
- 只有进入写盘阶段时才替换上一次备份。没有写入的运行、`--help`、`--dry-run`、没有磁盘报告的 `--diff`、`--status` 和 `fuck` 恢复自身都不会替换恢复点。新的写入运行只保留一份当前备份，不提供多代历史、自动过期或自动删除配置；恢复完成后备份仍保留，直到被下一次写入运行替换或被用户手动删除。默认位置不再受系统临时文件清理影响，但备份不是防删除存档，仍可能被用户或清理软件删除，或因存储故障丢失。
- 备份以明文保存，不添加应用层加密。访问限制依赖当前用户账户与备份目录权限，静态数据保护依赖系统全盘加密。若备份包含敏感内容，请在不再需要撤销时手动删除备份目录。
- 升级后只读取上述规则选定的备份根，不自动读取或迁移旧版本位于系统临时目录的备份。旧备份若尚未被清理，可在没有 RanaTextTool 进程运行时自行查找并手动移动：旧位置是系统临时目录下的 `RanaTextTool-<用户名>`（macOS 为 `$TMPDIR/RanaTextTool-$USER`，Windows 为 `%TEMP%\RanaTextTool-<用户名>`，Linux 为 `${TMPDIR:-/tmp}/RanaTextTool-<用户名>`）。请在升级后尚未运行新的写入命令时先运行 `fuck --status` 查看新路径；若新位置尚无恢复点，把旧目录整体移动并重命名为该路径（保留全部内容和私有权限）；若新位置已有恢复点，手动移动会将其替换，需要自行判断是否继续。移动时确保目录属于当前用户且仅当前用户可访问，不要只移动 `recovery.json`，载荷在 `runs/` 等项中。移动后再次运行 `fuck --status` 核对。手动移动不是自动升级路径，工具不保证旧备份仍存在、完整或能被识别。
- 恢复写回原绝对路径；即使文件和父目录已不存在也会重建目录。文件内容按原始字节恢复，权限、时间戳、ACL／扩展属性等元数据在可捕获范围内尽力还原。恢复会覆盖运行之后对这些路径的新改动，不生成冲突副本。
- 备份在改动前完成并校验；损坏或不完整的恢复点不会开始改动文件。并发写入／恢复用跨进程锁互斥，恢复单条失败后会继续其他独立条目并返回退出码 1。

```text
RanaTextTool fuck               # 从最近一次备份恢复
RanaTextTool fuck --dry-run     # 只列出将恢复、删除和创建的目录／文件操作
RanaTextTool fuck --status      # 显示实际备份路径、最近备份的时间和原命令等
RanaTextTool fuck --help
```

`fuck` 不接受输入路径、`--force`、`--quiet` 或其他选项，也不接受短选项或 `--status=value` 形式。`--status` 和 `--dry-run` 可以同时给出，此时只显示状态。`fuck --status` 无论有无备份都会先显示实际使用的备份路径；没有可用备份时，它仍成功并说明“尚无备份”；恢复或恢复预览返回 1。`fuck` 的参数错误返回 2，中断返回 130。

更细的备份范围、原子提交、冲突与中断规则见 [`fuck` 命令设计](docs/fuck-command-design.md)。

### 模块

- `trim_start`：删除每行行首空白（隐含 `trim_zw`）。
- `trim_end`：删除每行行尾空白（隐含 `trim_zw`）。
- `trim_zw`：删除行内任意位置不参与构成相邻字符的零宽字符、不可视格式控制字符、对象替换字符（U+FFFC）以及除制表符（U+0009）与换行符之外的 C0／DEL／C1 控制字符；制表符在行内保留，仅在行首尾裁剪时按空白处理，可见的替换字符 U+FFFD 保留。
- `trim`：等于 `trim_start` + `trim_end` + `trim_zw`。
- `fwidth`：全角拉丁字母、全角阿拉伯数字转半角。
- `replace`：把 `~ * # _ $` 转为 `〜 ＊ ＃ ＿ ＄`，把连续两个及以上的 `.`、`。` 或 `．`（可混用）合并为一个 `……`，把连续两个及以上的 `%` 合并为单个 `%`（单个 `.`、`。`、`．` 与 `%`、全角 `％` 不变）。
- `all` 等价于全部；`normalize` 不传 `--module` 时默认全部，传了就只执行所列模块及其隐含子模块。`convert` 不传时只转换字形，显式传入时沿用同一模块闭包作为转换前的前置清理。
- 规范化执行顺序固定为 trim 阶段 → `fwidth` → `replace`，与选项书写顺序无关；`convert` 启用规范化时，在此之后执行简繁转换。

### trim 清理字符清单

`trim` / `trim_zw` 使用固定名册清理不可视字符，不按 Unicode 类别泛删。下表列出会被 `trim_zw` 删除的全部码点与 Unicode 名称；`trim_start`、`trim_end` 隐含启用 `trim_zw`，`trim` 三者都启用。

#### 始终删除：零宽、格式与对象替换字符

以下字符在行内任意位置都会删除：

| 码点 | Unicode 名称 |
| --- | --- |
| U+00AD | SOFT HYPHEN |
| U+061C | ARABIC LETTER MARK |
| U+17B4 | KHMER VOWEL INHERENT AQ |
| U+17B5 | KHMER VOWEL INHERENT AA |
| U+180E | MONGOLIAN VOWEL SEPARATOR |
| U+1BCA0 | SHORTHAND FORMAT LETTER OVERLAP |
| U+1BCA1 | SHORTHAND FORMAT CONTINUING OVERLAP |
| U+1BCA2 | SHORTHAND FORMAT DOWN STEP |
| U+1BCA3 | SHORTHAND FORMAT UP STEP |
| U+1D173 | MUSICAL SYMBOL BEGIN BEAM |
| U+1D174 | MUSICAL SYMBOL END BEAM |
| U+1D175 | MUSICAL SYMBOL BEGIN TIE |
| U+1D176 | MUSICAL SYMBOL END TIE |
| U+1D177 | MUSICAL SYMBOL BEGIN SLUR |
| U+1D178 | MUSICAL SYMBOL END SLUR |
| U+1D179 | MUSICAL SYMBOL BEGIN PHRASE |
| U+1D17A | MUSICAL SYMBOL END PHRASE |
| U+200B | ZERO WIDTH SPACE |
| U+200E | LEFT-TO-RIGHT MARK |
| U+200F | RIGHT-TO-LEFT MARK |
| U+202A | LEFT-TO-RIGHT EMBEDDING |
| U+202B | RIGHT-TO-LEFT EMBEDDING |
| U+202C | POP DIRECTIONAL FORMATTING |
| U+202D | LEFT-TO-RIGHT OVERRIDE |
| U+202E | RIGHT-TO-LEFT OVERRIDE |
| U+2060 | WORD JOINER |
| U+2061 | FUNCTION APPLICATION |
| U+2062 | INVISIBLE TIMES |
| U+2063 | INVISIBLE SEPARATOR |
| U+2064 | INVISIBLE PLUS |
| U+2065 | （未分配码位，位于固定删除范围内） |
| U+2066 | LEFT-TO-RIGHT ISOLATE |
| U+2067 | RIGHT-TO-LEFT ISOLATE |
| U+2068 | FIRST STRONG ISOLATE |
| U+2069 | POP DIRECTIONAL ISOLATE |
| U+206A | INHIBIT SYMMETRIC SWAPPING |
| U+206B | ACTIVATE SYMMETRIC SWAPPING |
| U+206C | INHIBIT ARABIC FORM SHAPING |
| U+206D | ACTIVATE ARABIC FORM SHAPING |
| U+206E | NATIONAL DIGIT SHAPES |
| U+206F | NOMINAL DIGIT SHAPES |
| U+FEFF | ZERO WIDTH NO-BREAK SPACE（BOM） |
| U+FFF9 | INTERLINEAR ANNOTATION ANCHOR |
| U+FFFA | INTERLINEAR ANNOTATION SEPARATOR |
| U+FFFB | INTERLINEAR ANNOTATION TERMINATOR |
| U+FFFC | OBJECT REPLACEMENT CHARACTER |
| U+13430 | EGYPTIAN HIEROGLYPH VERTICAL JOINER |
| U+13431 | EGYPTIAN HIEROGLYPH HORIZONTAL JOINER |
| U+13432 | EGYPTIAN HIEROGLYPH INSERT AT TOP START |
| U+13433 | EGYPTIAN HIEROGLYPH INSERT AT BOTTOM START |
| U+13434 | EGYPTIAN HIEROGLYPH INSERT AT TOP END |
| U+13435 | EGYPTIAN HIEROGLYPH INSERT AT BOTTOM END |
| U+13436 | EGYPTIAN HIEROGLYPH OVERLAY MIDDLE |
| U+13437 | EGYPTIAN HIEROGLYPH BEGIN SEGMENT |
| U+13438 | EGYPTIAN HIEROGLYPH END SEGMENT |
| U+13439 | EGYPTIAN HIEROGLYPH INSERT AT MIDDLE |
| U+1343A | EGYPTIAN HIEROGLYPH INSERT AT TOP |
| U+1343B | EGYPTIAN HIEROGLYPH INSERT AT BOTTOM |
| U+1343C | EGYPTIAN HIEROGLYPH BEGIN ENCLOSURE |
| U+1343D | EGYPTIAN HIEROGLYPH END ENCLOSURE |
| U+1343E | EGYPTIAN HIEROGLYPH BEGIN WALLED ENCLOSURE |
| U+1343F | EGYPTIAN HIEROGLYPH END WALLED ENCLOSURE |

#### 始终删除：C0／C1 控制字符与 DEL

以下控制字符在行内任意位置都会删除。C0／C1 控制字符在 Unicode 中的正式名称多为 `<control>`，表中使用标准名称、缩写或 Unicode Name Aliases 中的名称。制表符 U+0009 和换行符 U+000A、U+000D 不在此表内：换行符由拆行处理，制表符在行内保留、仅在行首／行尾裁剪时按空白处理。

| 码点 | Unicode 名称 |
| --- | --- |
| U+0000 | NULL（NUL） |
| U+0001 | START OF HEADING（SOH） |
| U+0002 | START OF TEXT（STX） |
| U+0003 | END OF TEXT（ETX） |
| U+0004 | END OF TRANSMISSION（EOT） |
| U+0005 | ENQUIRY（ENQ） |
| U+0006 | ACKNOWLEDGE（ACK） |
| U+0007 | BELL（BEL） |
| U+0008 | BACKSPACE（BS） |
| U+000B | LINE TABULATION（VT） |
| U+000C | FORM FEED（FF） |
| U+000E | SHIFT OUT（SO） |
| U+000F | SHIFT IN（SI） |
| U+0010 | DATA LINK ESCAPE（DLE） |
| U+0011 | DEVICE CONTROL ONE（DC1） |
| U+0012 | DEVICE CONTROL TWO（DC2） |
| U+0013 | DEVICE CONTROL THREE（DC3） |
| U+0014 | DEVICE CONTROL FOUR（DC4） |
| U+0015 | NEGATIVE ACKNOWLEDGE（NAK） |
| U+0016 | SYNCHRONOUS IDLE（SYN） |
| U+0017 | END OF TRANSMISSION BLOCK（ETB） |
| U+0018 | CANCEL（CAN） |
| U+0019 | END OF MEDIUM（EM） |
| U+001A | SUBSTITUTE（SUB） |
| U+001B | ESCAPE（ESC） |
| U+001C | INFORMATION SEPARATOR FOUR（FS） |
| U+001D | INFORMATION SEPARATOR THREE（GS） |
| U+001E | INFORMATION SEPARATOR TWO（RS） |
| U+001F | INFORMATION SEPARATOR ONE（US） |
| U+007F | DELETE（DEL） |
| U+0080 | PAD（PADDING CHARACTER） |
| U+0081 | HOP（HIGH OCTET PRESET） |
| U+0082 | BPH（BREAK PERMITTED HERE） |
| U+0083 | NBH（NO BREAK HERE） |
| U+0084 | IND（INDEX） |
| U+0085 | NEL（NEXT LINE） |
| U+0086 | SSA（START OF SELECTED AREA） |
| U+0087 | ESA（END OF SELECTED AREA） |
| U+0088 | HTS（CHARACTER TABULATION SET） |
| U+0089 | HTJ（CHARACTER TABULATION WITH JUSTIFICATION） |
| U+008A | VTS（LINE TABULATION SET） |
| U+008B | PLD（PARTIAL LINE FORWARD） |
| U+008C | PLU（PARTIAL LINE BACKWARD） |
| U+008D | RI（REVERSE LINE FEED） |
| U+008E | SS2（SINGLE SHIFT TWO） |
| U+008F | SS3（SINGLE SHIFT THREE） |
| U+0090 | DCS（DEVICE CONTROL STRING） |
| U+0091 | PU1（PRIVATE USE ONE） |
| U+0092 | PU2（PRIVATE USE TWO） |
| U+0093 | STS（SET TRANSMIT STATE） |
| U+0094 | CCH（CANCEL CHARACTER） |
| U+0095 | MW（MESSAGE WAITING） |
| U+0096 | SPA（START OF PROTECTED AREA） |
| U+0097 | EPA（END OF PROTECTED AREA） |
| U+0098 | SOS（START OF STRING） |
| U+0099 | SGC（SINGLE GRAPHIC CHARACTER INTRODUCER） |
| U+009A | SCI（SINGLE CHARACTER INTRODUCER） |
| U+009B | CSI（CONTROL SEQUENCE INTRODUCER） |
| U+009C | ST（STRING TERMINATOR） |
| U+009D | OSC（OPERATING SYSTEM COMMAND） |
| U+009E | PM（PRIVACY MESSAGE） |
| U+009F | APC（APPLICATION PROGRAM COMMAND） |

#### 仅在无附着基线时删除：附着型零宽字符

以下字符只有在前面**不存在**可附着的基线字符时才删除；紧跟普通字符时保留，以免破坏组合重音、变体选择符、ZWJ 表情序列和标签序列。

| 码点 | Unicode 名称 |
| --- | --- |
| U+034F | COMBINING GRAPHEME JOINER |
| U+180B | MONGOLIAN FREE VARIATION SELECTOR ONE |
| U+180C | MONGOLIAN FREE VARIATION SELECTOR TWO |
| U+180D | MONGOLIAN FREE VARIATION SELECTOR THREE |
| U+180F | MONGOLIAN FREE VARIATION SELECTOR FOUR |
| U+200C | ZERO WIDTH NON-JOINER |
| U+200D | ZERO WIDTH JOINER |
| U+FE00–U+FE0F | VARIATION SELECTOR-1 … VARIATION SELECTOR-16 |
| U+E0001 | LANGUAGE TAG |
| U+E0020–U+E007F | TAG SPACE … CANCEL TAG（96 个 TAG 字符） |
| U+E0100–U+E01EF | VARIATION SELECTOR-17 … VARIATION SELECTOR-256 |

未列出的字符不会被 `trim_zw` 删除；例如可见的替换字符 U+FFFD、盲文空位 U+2800 和 Hangul 填充符保持原样。

#### 空白字符（行首／行尾裁剪）

`trim_start` 与 `trim_end` 通过 .NET 的 `String.TrimStart()`／`String.TrimEnd()` 裁剪行首／行尾空白，底层使用 `Char.IsWhiteSpace` 的 Unicode 空白判定。.NET 会将哪些字符视为空白，请查阅 Microsoft Learn 的官方文档：[Char.IsWhiteSpace 方法](https://learn.microsoft.com/zh-cn/dotnet/api/system.char.iswhitespace?view=net-10.0)（该页 Remarks 列出 .NET 认可的 Unicode 空白字符与 Unicode 类别）。

- 行内：U+000B、U+000C、U+0085 已列入上方控制字符表，会在行内任意位置清除；其余空白字符（如 U+00A0、U+2000–U+200A、U+2028、U+2029、U+3000 及制表符 U+0009）在行内保留，仅在行首／行尾被裁剪。
- 换行符 U+000A、U+000D 用于拆行，不会进入单行内容；制表符 U+0009 在行内保留，仅在行首／行尾裁剪时按空白处理。

### 行区间

区间使用方括号或圆括号表示端点是否包含，例如 `(1, 12]`、`[5, 5]`、`(-2, -13]`。正整数从头数，负整数从尾数，不能用 0，不能跨零点，端点按绝对值从小到大排列。多个区间取并集，`--exclude` 优先于 `--include`，超出文件边界的端点自动裁剪。

### 解码、编码与编码名称

`--decode <ENC>` 和 `--encode <ENC>` 都适用于 `normalize` 与 `convert`，可以单独或同时使用。

| `--decode` | `--encode` | 输入解码 | 输出编码 |
| --- | --- | --- | --- |
| 未指定 | 未指定 | 自动识别 | 尽量沿用输入编码；写回字符无法表示时该文件失败，并提示用 `--encode` 手动指定输出编码 |
| 指定 | 未指定 | 指定编码 | 沿用 `--decode` 的编码 |
| 未指定 | 指定 | 自动识别 | 指定编码 |
| 指定 | 指定 | 指定编码 | 指定编码 |

- 指定 `--decode` 后不做自动识别并跳过二进制检测；只指定 `--encode` 或两者都不指定时，输入仍自动识别并按原规则跳过疑似二进制文件。
- 编码名称先去除首尾空白、转成小写，并把 `_` 转成 `-`，因此 `UTF_16_LE` 等价于 `utf-16-le`。程序自行识别的全部名称（共 15 个）为：
    - `utf-8`、`utf8`、`utf-8-sig`；
    - `utf-16`、`utf16`、`utf-16-le`、`utf-16le`、`utf-16-be`、`utf-16be`；
    - `utf-32`、`utf32`、`utf-32-le`、`utf-32le`、`utf-32-be`、`utf-32be`。
- 不在该列表中的名称直接交给 .NET `Encoding.GetEncoding` 解析（程序已注册 `CodePagesEncodingProvider`），如 `gb18030`、`gbk`、`big5`；名称无效是用法错误，退出码为 2。
- 未指定 `--encode` 时沿用解码确定的编码、BOM 与字节序。指定 `--encode` 且目标编码与当前编码相同时保留原有 BOM 和字节序；换成不同编码时不迁移旧 BOM，`utf-8-sig` 始终写出 UTF-8 BOM。泛名 `utf-16`／`utf-32` 在输入带同族 BOM 时沿用该字节序，否则默认小端且不添加 BOM。
- 自动路径与显式路径的解码、编码都使用严格回退：遇到无效字节或目标编码无法表示的字符时，该文件记失败，不使用替换字符，也不悄悄改用其他编码。

#### .NET 支持的编码名称

[Microsoft Learn：Encoding 类的“编码列表”](https://learn.microsoft.com/zh-cn/dotnet/api/system.text.encoding?view=net-10.0#list-of-encodings)列出了 .NET 支持的编码、代码页以及对应的 `EncodingInfo.Name`／`DisplayName`。程序已注册 `CodePagesEncodingProvider`，因此该文档中通过此提供程序启用的代码页也可使用。

自行识别列表之外的名称交给 `Encoding.GetEncoding(name)` 解析；名称最终以能否被严格解析为准。`Encoding.GetEncodings()` 返回当前注册的编码列表，但不会列出所有可接受别名。例如本次 .NET 10 环境的列表不含 `gbk`，但 `Encoding.GetEncoding("gbk")` 可以解析到标准名 `gb2312`，所以 `gbk` 仍可直接用作参数。

### diff 与编码

- `--diff` 时 stdout 只包含 unified diff；逐文件状态与汇总写入 stderr。
- diff 按 LF 输出，零宽／控制／格式字符以 `\uXXXX`／`\UXXXXXXXX` 转义，制表符原样保留；上下文默认为前后各 3 行。
- 自动编码识别顺序：UTF-32／UTF-16／UTF-8 BOM → 严格 UTF-8 → GB18030。默认沿用识别出的编码写出并保留 BOM、UTF-16/32 字节序和原有换行符；`--encode` 可指定另一种输出编码。
- 疑似二进制（前 8 KiB 有 NUL 且无受支持 BOM）默认跳过；`--decode` 可绕过此判断。
- 行尾按 CRLF／LF／CR 保留并处理，其他 Unicode 分隔符不作为换行边界。空白和 Unicode 类别使用 .NET 原生判定。

### 控制台输出

- stdout 只写 unified diff 正文（`--diff`／`--diff-output -`）；`--help`／`--version` 仍由 Spectre 写到 stdout。状态、错误、汇总全部写 stderr。
- 逐文件状态以标签开头：`[OK]`（已写入）、`[SAME]`（无变化）、`[SKIP]`（跳过）、`[DRY]`（dry-run 将写入）、`[DIFF]`（diff 预览将修改）、`[ERR]`（失败）。
- 汇总行形如 `[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。`；`--diff`／`--dry-run` 的原文首前缀去掉括号后以半角方括号附在句末（`[diff 预览，未修改文本文件]`／`[预览模式，未写入文件]`）；成功保存 diff 报告时在句号前追加 `；diff 报告：<路径>`；有失败时汇总标签改为 `[ERROR]`。
- 仅当 stderr 是交互终端且未设置 `NO_COLOR`、`TERM` 不为 `dumb` 时才着色与生成路径链接；重定向时输出纯文本，剥离 ANSI 后与纯文本逐字一致，且不会自动折行。
- 完整标签色、行模板、`--quiet` 可见性与错误分类见[控制台输出规范](docs/console-output-spec.md)。

### 原地替换与元数据

`--in-place` 先写入同目录临时文件再原子替换；内容无变化时不写盘，元数据保持原样。替换成功时会尽力保留：

- Unix 权限位；Linux 还会复制扩展属性。
- macOS 额外保留所有者／组、扩展属性、ACL、出生时间与文件 flags（flags 在替换后应用）。
- Windows 保留只读属性与创建时间，并复制 DACL（访问控制列表）；只读取并写回 DACL，不复制所有者、组、SACL（审计）或完整性标签。
- 任何辅助元数据的读取或恢复失败都会静默跳过，不会让文本替换失败。普通另存仅沿用权限位（Unix 模式／Windows 只读属性），不复制 ACL。
- 权限预检或 `--force` 临时授权的原始元数据会先捕获、结束后恢复，详见下节。

### 权限预检与 --force

读取任何输入文件之前，程序会按当前用户的实际访问权限做预检（Unix 使用 `access(2)`，覆盖权限位与扩展 ACL；Windows 尝试以读／写方式打开文件，覆盖 ACL 与只读属性）；`--in-place` 还会额外检查源文件的写权限。

- 当前用户不可读：该文件记 `[SKIP]`，不读取内容；提示先放行读取权限，或使用 `--force` 临时授权。
- `--in-place` 当前用户可读但不可写：该文件记 `[SKIP]`，不修改原文件；提示改用另存模式写入新文件，或放行写权限／使用 `--force` 临时授权。
- 权限不足的跳过不会让退出码变为 1；只有其它失败才返回 1。
- 只有指定 `--force` 才会临时补足所缺权限：Unix 追加文件所有者的读／写权限位并重新探测；Windows 清除只读属性，必要时为当前用户临时追加完全控制 ACE，若显式拒绝 ACE 仍阻止访问则暂用受保护的临时 DACL（先备份原 DACL）。无法获得访问时该文件记 `[ERR]`。
- 授权前先捕获原始元数据，操作成功或失败后都会尽力恢复原权限；原地替换后的文件也保留原始权限位／ACL／只读属性。非原地模式在读完源文件后立即恢复，因此另存副本沿用原始权限位。
- `--force` 不会越过“非原地输出不得覆盖输入文件”的保护；目录写权限等其它 I/O 条件不在预检范围内，失败时照旧记 `[ERR]`。

### 退出码

| 退出码 | 含义 |
| --- | --- |
| `0` | 全部成功，包含无变化、目标已存在而跳过、权限不足跳过、二进制跳过与 diff 预览。 |
| `1` | 至少一个文件处理失败或报告写入失败。 |
| `2` | 参数错误、未知模块、非法行区间、输入不存在、路径／输出冲突。 |
| `130` | 用户中断。 |

## 示例

```powershell
# 单个文件原地处理
RanaTextTool normalize note.txt --in-place

# 批量原地处理目录及其子目录
RanaTextTool normalize ./input -r -i

# 只启用 replace 模块
RanaTextTool normalize note.txt -i --module replace

# 只处理正数第 2–11 行，并跳过第 5 行
RanaTextTool normalize note.txt -i --include "(1, 12)" --exclude "[5, 5]"

# 只读预览，并保存 diff 报告
RanaTextTool normalize ./input -r -i --diff-output changes.diff

# 批量另存到 cleaned/，保留目录内相对路径
RanaTextTool normalize ./input -r --outdir ./cleaned

# 简体转繁体，默认另存为 note.converted.txt
RanaTextTool convert note.txt --s2t

# 繁体转简体，先清理再转换并原地替换
RanaTextTool convert chapter.md --t2s --module trim,replace --in-place

# 用完整目标名称只读预览目录转换结果
RanaTextTool convert ./input -r --to traditional --diff

# GBK 输入转为带 BOM 的 UTF-8 输出
RanaTextTool normalize note.txt --decode gbk --encode utf-8-sig --in-place

# 只强制输出 GBK；输入自动识别
RanaTextTool convert note.txt --s2t --encode gbk

# 对上一次真正写入的运行预览恢复，再执行恢复
RanaTextTool fuck --dry-run
RanaTextTool fuck

# 查看实际备份路径、最近一次备份的时间、原命令和参数
RanaTextTool fuck --status
```

## 安装

RanaTextTool 是一个 .NET 全局工具。执行 `dotnet pack RanaTextTool.csproj` 后，`.nupkg` 位于 `./nupkg/`。

```powershell
dotnet tool install RanaTextTool --global --add-source <Source_Path> [--version 2.16.2]
```

安装后运行 `RanaTextTool normalize --help`、`RanaTextTool convert --help` 或 `RanaTextTool fuck --help`。

## 开发

### 依赖项

- [Spectre.Console](https://github.com/spectreconsole/spectre.console) 与 Spectre.Console.Cli：终端渲染和命令参数解析。
- [Microsoft.Extensions.DependencyInjection](https://github.com/dotnet/runtime)：依赖注入。
- [NaturalSort.Extension](https://github.com/tompazourek/NaturalSort.Extension)：目录扫描的自然排序。
- [DiffPlex](https://github.com/mmanela/diffplex) 1.9.0（Apache-2.0）：行级差异计算与 unified diff 渲染。
- [OpenccNetLib](https://github.com/laisuk/OpenccNet) 1.8.0（代码 MIT；内嵌的 OpenCC 词库为 Apache-2.0）：本地简繁转换。详见[第三方声明](THIRD-PARTY-NOTICES.md)。
- GB18030 编解码使用 .NET 10 自带的 `System.Text.Encoding.CodePages`（运行时已包含，无需额外包引用）。
- Windows ACL 使用 .NET 10 共享框架自带的 `System.Security.AccessControl` 与 `System.IO.FileSystem.AccessControl`，无需额外包引用。

### 构建与测试

```bash
dotnet format RanaTextTool.slnx
dotnet format RanaTextTool.slnx --verify-no-changes --severity warn
dotnet build RanaTextTool.slnx
dotnet test tests/RanaTextTool.Tests/RanaTextTool.Tests.csproj
dotnet pack RanaTextTool.csproj
```

项目使用 `RanaTextTool.slnx` 解决方案组织主工程与测试工程，SDK 版本由 `global.json` 固定，依赖版本由两个 `packages.lock.json` 锁定；CI 使用 `dotnet restore RanaTextTool.slnx --locked-mode` 还原并分别在 Windows 与 Linux 上运行测试。测试项目位于 `tests/RanaTextTool.Tests/`。架构、处理规则与实现细节见[设计文档](docs/reference-design.md)；运行前备份与 `fuck` 恢复的行为契约见 [fuck 命令设计](docs/fuck-command-design.md)。

代码风格由根目录的 `.editorconfig` 定义，`Directory.Build.props` 中的 `EnforceCodeStyleInBuild=true` 让 `dotnet build` 在构建期报告 IDE 代码风格诊断；CI 使用 `-p:TreatWarningsAsErrors=true` 将警告视为错误，并在 Windows 与 Linux 上运行 `dotnet format RanaTextTool.slnx --no-restore --verify-no-changes --severity warn` 校验格式。

## 许可证

本项目采用 MIT 许可证，详见 [LICENSE](LICENSE)。第三方组件与词库声明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## 版本历史

| 版本号 | 更新内容 |
| --- | --- |
| v2.16.2 | 启用更严格的代码分析规则（IDE0005、SYSLIB1054、IDE0330、CA1507、CA1508、CA1510–CA1513、CA1517、CA2101）：全部 P/Invoke 从 `DllImport` 迁移为 `LibraryImport` 并显式指定字符串封送（libc UTF-8、Windows UTF-16），清理无用 using，修复 `fuck --status` 死代码条件；`Directory.Build.props` 启用 `GenerateDocumentationFile` 以在构建期检查 IDE0005；行为不变，测试总数 242。 |
| v2.16.1 | 强制代码风格：根目录新增 `.editorconfig` 与 `Directory.Build.props`（`EnforceCodeStyleInBuild=true`），统一常量命名、`var`、表达式主体、集合表达式等风格；CI 增加 `dotnet format --verify-no-changes` 校验并将警告视为错误；行为不变，测试总数 242。 |
| v2.16.0 | 依赖升级：`Spectre.Console`／`Spectre.Console.Cli` 升至 0.58.0，`Microsoft.Extensions.DependencyInjection` 升至 11.0.1；测试依赖 `coverlet.collector` 升至 10.1.1、`Microsoft.NET.Test.Sdk` 升至 18.13.0、`xunit.runner.visualstudio` 升至 4.0.2；同步更新锁文件与文档。 |
| v2.15.0 | `replace` 模块的省略号规则新增触发字符半角逗号 `,`、全角逗号 `，`（U+FF0C）与间隔号 `·`（U+00B7），可与 `.`、`。`、`．` 混用整体替换为 `……`；单个 `,`、`，`、`·` 与已有省略号不变；同步更新测试、README 与设计文档。 |
| v2.14.0 | `replace` 模块的省略号规则新增触发字符全角点 `．`（U+FF0E），可与 `.`、`。` 混用整体替换为 `……`；单个 `．` 与已有省略号不变；同步更新测试、README 与设计文档。 |
| v2.13.0 | 备份改存当前用户的本地应用数据目录，支持 `RANATEXTTOOL_BACKUP_ROOT` 覆盖和 `~/.RanaTextTool` 解析失败回退；`fuck --status` 显示实际备份路径；旧系统临时目录备份不自动迁移；同步更新帮助、测试与文档。 |
| v2.12.0 | 提升 `trim` 清理能力：`trim_zw` 新增删除对象替换字符（U+FFFC）、行间注释锚点（U+FFF9–FFFB）、埃及圣书体格式控制（U+13430–1343F）、高棉语固有元音（U+17B4–U+17B5），以及除制表符与换行符外的 C0／DEL／C1 控制字符；制表符与可见的替换字符 U+FFFD 保留。同步更新测试、README 与设计文档。 |
| v2.11.0 | 新增 `normalize`／`convert` 的运行前恢复点与 `fuck` 恢复命令：`--status`、`--dry-run`、单备份覆盖、原路径重建、文件／目录与元数据恢复、跨进程锁和损坏校验。 |
| v2.10.0 | 控制台输出按规范美化：逐文件标签语义着色，汇总行改为 `[SUCCESS]`／`[ERROR]` 完成格式并带原文首前缀，错误统一 `[ERR]`，成果物路径可点击；新增 `docs/console-output-spec.md`。 |
| v2.9.0 | `replace` 模块新增规则：把连续两个及以上的 `%` 整体替换为单个 `%`；同步更新帮助描述、README 与设计文档。 |
| v2.8.0 | 以独立的 `--decode` 与 `--encode` 取代 `--encoding`：可分别强制输入解码和输出编码，仅传 `--decode` 时该编码也用于输出，仅传 `--encode` 时输入自动识别；同步更新 help、README 与 Microsoft .NET 编码列表链接。 |
| v2.7.0 | 新增本地简繁转换命令 `convert`，支持 `--to`（simplified／traditional）、`--s2t`、`--t2s`，复用全部现有文件作业选项；`normalize` 下传入方向选项会提示更换命令。 |
| v2.6.0 | 读取／原地写入前新增权限预检；权限不足默认跳过并提示，`--force` 可临时授权并在结束后恢复原权限（含 Windows 只读属性与 DACL）。 |
| v2.5.0 | Windows 原地替换新增 DACL（访问控制列表）保留；只复制 DACL，失败时静默降级。 |
| v2.4.2 | `replace` 模块新增 `_`→`＿`（U+FF3F）、`$`→`＄`（U+FF04）全角替换。 |
| v2.4.1 | 引入 DiffPlex 1.9.0 行级 diff 与 unified 渲染，改善大差异对齐并提升可读性。 |
| v2.4.0 | 首个 .NET 10 版本；实现批量规范化、目录自然排序、行区间、自动编码、原子写入、diff 预览与报告。 |
