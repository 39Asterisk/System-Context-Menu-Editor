# System-Context-Menu-Editor

Rename "Folder" and "Shortcut" in the Context Menu.

**新建菜单改名** 可以分别修改 Windows 右键“新建”菜单中**文件夹**和**快捷方式**的菜单文字与初始名称。工具只作用于当前登录用户，已有文件、现有快捷方式和其他新建类型保持原样。

**[下载 Windows 版 EXE](https://github.com/39Asterisk/System-Context-Menu-Editor/releases/latest/download/System-Context-Menu-Editor.exe)** · [查看发行说明和校验值](https://github.com/39Asterisk/System-Context-Menu-Editor/releases/latest)

双击 `System-Context-Menu-Editor.exe` 即可运行。适用于带 .NET Framework 4.8 或更高版本的 Windows 10 / 11 桌面系统。运行时无需安装、联网、管理员权限或后台常驻。

![编辑界面及菜单预览](docs/preview.png)

## 如何使用

1. 点击 **初始化** 解锁输入框。初始化不改菜单，不导入或备份原先的个性化设置。解锁状态在关闭程序后保留。
2. 按需填写一项或多项。右侧预览随输入更新。光标停留在输入框上可查看 Windows 默认名称。
3. 点击 **应用更改** 或按 `Ctrl+S`。程序只写入改动的字段。再次打开工具可以继续编辑本工具保存的名称。
4. 关闭已展开的菜单，在桌面或普通文件夹空白处重新右键，展开“新建”。程序可以直接关闭。
5. 点击 **还原 Windows 默认** 并确认，四个字段都会恢复为系统语言对应的默认名称，随后重新锁定。无需先初始化即可还原。

**还原会覆盖这四个字段原有的所有自定义名称，包括其他工具设定的名称。** 不提供恢复个人旧配置的功能。如果只想放弃尚未保存的输入，使用“重新读取”或 `F5`。如果仅需将本工具改过的一项恢复默认，在对应输入框填入提示里的默认名称并应用。

| 输入位置 | 示例 | 作用 |
| --- | --- | --- |
| 文件夹 · 菜单文字 | 项目归档 | 右键 → 新建 → 项目归档 |
| 文件夹 · 初始名称 | 待归档 | 创建时，资源管理器给出的文件夹名称 |
| 快捷方式 · 菜单文字 | 常用入口 | 右键 → 新建 → 常用入口 |
| 快捷方式 · 初始名称 | 新入口 | Windows 创建的初始占位文件名，由系统添加 `.lnk` |

**快捷方式向导仍由 Windows 提供。** 选择目标后，向导可能依据应用或文件名重新建议名称。要指定最终名称，请在向导的命名页确认。重名时的编号、目标路径长度限制和系统语言由资源管理器处理。

### 输入限制

- 菜单文字最多 60 个 UTF-16 单元，初始名称最多 120 个。这是工具预留显示与重名编号空间的限制，普通汉字通常占 1 个单元，部分表情占 2 个。
- 名称不能空白或含首尾空格、换行和控制字符。自定义菜单中的 `&` 按普通字符处理。
- 初始名称不能包含 `\ / : * ? " < > |`，不能以句点结尾，不能使用 `CON`、`NUL.txt`、`LPT1` 等保留名。快捷方式初始名称无需填写 `.lnk`。详见 [Windows 文件命名规则](https://learn.microsoft.com/zh-cn/windows/win32/fileio/naming-a-file)。

## 持久化与还原

Windows 的内置“新建”项使用间接字符串。程序将改动的名称写入本地字符串资源，在 Windows 成功读回后才提交注册表引用。**自定义生效期间请保留 `%LOCALAPPDATA%\NewMenuNames\Strings` 目录**。程序本身可移动。

| 位置 | 用途 |
| --- | --- |
| `HKCU\Software\Classes\Folder\ShellNew` | 文件夹的 `MenuText` 和 `ItemName` |
| `HKCU\Software\Classes\.lnk\ShellNew` | 快捷方式的 `MenuText` 和 `ItemName` |
| `HKCU\Software\NewMenuNames\Revision` | 初始化标记和并发校验版本 |
| `%LOCALAPPDATA%\NewMenuNames\Strings\Names-*.dll` | 本地文字资源，由无应用逻辑的内嵌模板生成 |

还原采用 `shell32.dll` 的标准资源号。文件夹对应 `30317 / 30396`，快捷方式对应 `30318 / 30397`，顺序均为菜单文字、初始名称。机器级值等于标准引用时删除当前用户的覆盖值。若机器级值缺失或已被修改，则为当前用户写入标准引用。保留 `Handler`、`Directory`、`Config`、`IconPath` 等设置，不涉及机器级写入、全局命名模板或系统 DLL。

保存使用用户级互斥锁、并发版本检查和注册表事务。未提交的事务在失败或进程退出时回滚。资源库先于注册表创建，异常退出或资源文件正被占用时，可能留下不再被引用的小文件。还原不依赖这些文件仍然存在。

## 常见问题

- **仍显示旧名称。** 先关闭右键菜单并重新打开。Windows 11 还可在“显示更多选项”中核对传统菜单。不同版本及第三方菜单可能使用独立缓存。若仍未刷新，先完成文件操作并保存工作，再通过任务管理器重启“Windows 资源管理器”或注销后登录。工具不会强制重启进程。
- **窗口提示其他位置有更改。** 先记下未保存的输入，按 `F5`，确认重新读取后再编辑。过期窗口不会直接覆盖新的设置。
- **提示资源缺失。** 重新输入需要自定义的名称并应用，或直接还原 Windows 默认。若删掉了 EXE，重新构建或取回 EXE 后仍可还原。
- **权限或事务错误。** 请使用自己的普通 Windows 账户运行。若系统策略阻止写入、事务或本地资源加载，程序会报告错误。请勿修改系统目录的权限。
- **菜单项本身缺失或系统模板影响命名。** 本工具只负责两项的名称，无法修复被删除的 Shell 处理程序，也不会覆盖其他软件设置的全局命名模板。
- **停止使用。** 如需移除自定义，先确认“还原 Windows 默认”成功，再关闭程序并删除 EXE。单独删除 EXE 不会撤销已经应用的配置。

## 从源码构建

在本目录打开 PowerShell，执行以下命令。使用 Windows 自带的 .NET Framework MSBuild 和 C# 编译器，无 NuGet 依赖。

```powershell
.\build.cmd
```

产物为 `dist\新建菜单改名.exe`。需要重新生成多尺寸应用图标时，先执行 `.\build.cmd icon` 再构建。也可在安装了 .NET Framework 4.8 开发工具的 Visual Studio 中打开 [NewMenuNames.csproj](NewMenuNames.csproj)。

### 运行隔离测试

```powershell
.\build.cmd test
```

测试程序在 `HKCU\Software` 和 `HKCU\Software\Classes` 下使用独立的随机测试子树，在 `build` 下创建临时目录。它调用真实 Windows Shell 的传统新建菜单处理程序，使用仅限测试进程的重定向注册表视图。测试快捷方式时使用无向导的占位文件，以免启动交互式向导。正常退出时清理测试子树和临时目录，并保留 `build\*.png` 界面渲染供检查。测试不要求将自定义应用到日常使用的右键菜单。

## 源码索引

- [架构规划](ARCHITECTURE.md) 记录需求边界、技术选择和验收顺序。
- [窗口布局](src/MainWindow.xaml) 与 [交互逻辑](src/MainWindow.cs) 处理输入、预览和二次确认。
- [字段与校验](src/Names.cs)、[应用服务](src/MenuService.cs) 实现默认映射、初始化、应用与还原。
- [注册表事务](src/RegistryStore.cs)、[字符串资源](src/StringResources.cs) 和 [空资源模板](src/StringTemplate.cs) 隔离 Windows API。
- [集成测试](tests/Tests.cs)、[Shell 测试](tests/ShellProbe.cs) 和 [窗口测试](tests/WindowTests.cs) 验证系统行为及错误处理。

## 许可证

本项目采用 [GNU General Public License v3.0](LICENSE)。
