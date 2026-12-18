# 贡献指南

## 代码约束

源码按功能拆分在 `src/`，入口为 `build/program.cs`。两版各生成一个独立 exe，不引入第三方运行时库。新增管理版专属模块时，检查 `build/build.ps1` 的排除清单和 `ADMIN_EDITION` 条件编译。

```
语言      C# 5（不能使用字符串插值、?.、nameof、表达式体成员等 C# 6+ 语法）
UI        WinForms
运行时    .NET Framework 4.8（Windows 自带）
编译      csc.exe /target:winexe /platform:x64
第三方库  无
```

## 不要做的事

- 不启用 `SetProcessDPIAware`：本程序使用绝对坐标布局，启用后 125% 缩放下控件会错位
- 不删除底部免责声明（`APP_NOTICE`）
- 不改动现有控件的坐标与尺寸，除非同时在 100% / 125% / 150% 缩放下验证过
- 不在代码里写死服务器 IP

## 提交

```
feat(模块): 简述
fix(模块): 简述
chore: 简述
```

在 `dev` 开发，代码改动后运行 `pwsh -File build\verify.ps1` 验收两版。按版别独立升版，见[发布流程](docs/运维备忘-线上发布.md)。
