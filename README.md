# JumpMeow Setup

[![点个Star谢谢喵](https://img.shields.io/github/stars/imjumping/jumpmeowsetup)](https://github.com/imjumping/jumpmeowsetup)

因为Inno Setup不满足我的审美(无恶意)，所以我打算写一个这个安装器。

这个安装器极度重量级，但是易用，也不失美观性，支持签名，也完全支持Linux + Windows双平台。

**因为MACOS已经有自带的安装程序，所以不打算开发mac平台**

后端是**Unity6**

## 注意事项

`JumpMetupIDE`和`JumpSetup`都存在于这个项目，两个通过宏定义/Unity6构建配置文件切换宏/限制打包可用场景的方式区别editor和安装器，
构建`JumpMetupIDE`后，把`JumpSetup`打包到`JumpMetupIDE`的目录下的文件夹`SetupBIN/JumpSetupBIN`

构成下面的结构：

```FileTree
JumpMetupIDE/
- JumpMeowSetup.exe
- UnityPlayer.dll
- UnityCrashHandler64.exe
- JumpMeowSetup_Data/里面的文件
- SetupBIN/
  ⊢-JumpMeowBIN
    - JumpMeowSetup.exe
    - UnityPlayer.dll
    - UnityCrashHandler64.exe
```

这么做IDE就能开始用了，用来把一个文件夹打包成用`SetupBIN`文件做的安装包，如果你不放`SetupBIN`，那IDE将无法正常启动。

## 开始介绍喵！

### 所有你管得着的逻辑：

