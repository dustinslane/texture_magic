# Texture Magic 纹理工具

批量裁剪、缩放和压缩 GTA V 与 FiveM 的纹理。支持 PNG、DDS 和 YTD，可直接处理 YTD 内的纹理。

2026 年 12 月 16 日修改版，包含简体中文界面、可调并发数和 YTD 内纹理并行处理。

## 使用方法

1. 点击「选择文件」选择 PNG、DDS 或 YTD 文件，或点击「选择文件夹」自动收集该文件夹及子文件夹中的这些文件。应将使用相同 UV 布局的纹理放在同一批处理。
2. 按需启用「填充背景颜色」「裁剪纹理」或「缩放纹理」。可设置裁剪边距、目标宽高，或勾选「正方形纹理」。
3. 选择 DDS 压缩格式。无需透明度时可选 DXT-1，需要保留透明度时可选 DXT-5。
4. 选择「并发数」并点击「开始处理」。界面显示已处理的文件数、纹理数和当前并行的处理项数。
5. 若要停止，点击「取消」。程序会等待正在运行的图像操作退出。已经写入的输出会保留。

DDS 输出与输入文件位于同一目录。独立 PNG 和 DDS 默认输出为 `0.dds`、`1.dds` 等文件。勾选「同时将 YTD 中的纹理导出为 DDS」后，每张纹理会分别写入 `0_0000.dds`、`0_0001.dds` 等文件。已有 DDS 文件时自动追加编号。

**YTD 会原地更新，处理前请备份。** 只有该 YTD 的所有纹理成功转换后，程序才会替换原 YTD。
遇到 `invalid slice pitch` 等转换错误时，会跳过对应文件，保留原文件并在结果中提示。YTD 处理中已经导出的 DDS 文件会保留。

## 并发设置

并发数默认使用当前进程可用的全部逻辑处理器。独立图片和 YTD 内的纹理共用这个上限。单个 YTD 有足够多的纹理时，程序可以同时处理多张。处理超大纹理、内存紧张或需要同时运行其他程序时，可以调低并发数。

单颗 Xeon E5-2690 v2 有 10 核 20 线程。双路系统启用超线程且两颗 CPU 都可用时，Windows 通常显示 40 个逻辑处理器。若程序只显示 20，请先对照任务管理器「性能 → CPU」里的插槽数和逻辑处理器数。若 Windows 显示 40 而程序显示 20，检查进程的 CPU 相关性或启动环境的 CPU 限制，然后重启程序。

## 构建

使用 64 位 Windows 10 或 Windows 11 和 [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)。

```powershell
dotnet build TextureMagic.sln -c Release
dotnet run --project TextureMagic -c Release
```

## 效果示例

| 处理前 | 处理后 |
| --- | --- |
| ![处理前的纹理](img/before.png) | ![处理后的纹理](img/after.png) |

## 致谢

- 原作者 [Dustin Slane](https://github.com/dustinslane/texture_magic) · [支持原作者](https://streamelements.com/dustin_slane/tip)
- [Magick.NET](https://github.com/dlemstra/Magick.NET)
- [CodeWalker](https://github.com/dexyfex/CodeWalker)
- 应用图标由 [Freepik](https://www.flaticon.com/free-icons/magic) 和 [Merchadew](https://www.flaticon.com/free-icons/duck) 提供

软件按现状免费提供，详见 [LICENSE](LICENSE)。
