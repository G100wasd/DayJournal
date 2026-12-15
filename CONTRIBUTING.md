# 参与 Day Journal 开发

项目的设计与开发分工见 [README 的贡献者部分](README.md#贡献者)。

## 在空白日记本里测试

如果你平时就用这个仓库里的程序写日记，请在单独的本地目录克隆项目做开发。运行项目中的 `release\DayJournal.exe` 会读写该项目根目录里的日记。单独把 EXE 复制到空目录运行，便可使用一本独立的空白日记本。

在装有 .NET Framework 4.8 Developer Pack 和 .NET 桌面构建工具的 Windows 上，从项目根目录执行以下命令。

```powershell
powershell.exe -NoProfile -STA -File .\Build.ps1 -Rebuild
powershell.exe -NoProfile -STA -File .\tests\Run.ps1 -Mode Run
```

第二条命令在 `.test` 中生成临时数据，执行无窗口测试。修改界面或动画时，可在桌面空闲时去掉 `-Mode Run` 运行界面回归测试。各组检查的范围见[格式与验证](格式与验证.md#本机验证)。

## 公开提交前检查隐私

- 用临时文字和生成的图片复现问题。上传截图前检查日历标记、照片、正文、文件名和透明窗口后面的桌面。
- `.dayJournal` 文件可以直接解压。即使只想报告一张图片的问题，上传整个文件也会公开正文、其他图片和保存时间。
- 用 `git diff --cached --name-only` 检查将要提交的文件。请把 `日记`、`导出`、`.local` 和测试输出留在本机。
- 构建会更新仓库中已跟踪的 `release/DayJournal.exe`。仅提交源码改动时，可按文件名暂存源码，避免附带本地生成的二进制文件。

## 共同署名

多人合作时，可在提交说明末尾空一行，添加 [GitHub 共同作者署名](https://docs.github.com/en/pull-requests/how-tos/commit-changes/creating-a-commit-with-multiple-authors)。使用贡献者愿意公开且与其账户关联的邮箱。
