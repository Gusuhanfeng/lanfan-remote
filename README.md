# 澜翻远程

澜翻工作室 / Wave wave studio

[项目仓库](https://github.com/Gusuhanfeng/lanfan-remote) · [AGPL-3.0 许可证](LICENSE.txt) · [第三方组件与署名](THIRD-PARTY.md)

Windows 远程连接内测产品。使用同一个账号管理自己的设备，提供远控、文件、独立终端和虚拟显示入口。

客户端采用黑白简约布局，将“我的设备”“本机设置”“我的账号”分开。中文使用楷体，英文和数字优先使用 Times New Roman；未安装相应字体时由系统回退。设备列表支持搜索，离线设备与未授权功能不可发起连接。

## 开始使用

1. 在两台 Windows 10 / 11 64 位电脑安装，登录同一个账号。
2. 点击“配置引擎并绑定本机”，按需开放权限，确认管理员提示。
3. 从在线设备列表发起连接。虚拟显示需先配置驱动。

管理器需 .NET Framework 4.8。已有远控引擎时不会自动覆盖，请先备份原配置。开源许可证保留原文。

## 软件更新

仅提供一个 Windows 安装版。启动时检查更新，也可点击窗口中的“检查更新”；发现新版后自行选择下载安装，显示下载进度，校验通过后打开中文安装向导。安装目录、账号和设备配置保留，不自动重新配置远控服务或驱动。0.1.2 及更早的客户端需先手动安装一次新版，之后可从软件内更新。

更新元数据通过 HTTPS 获取并验证内置公钥对应的 RSA-SHA256 签名；安装文件校验大小和 SHA-256，失败时不会安装。签名用于验证本产品发布来源，不等同于 Windows 商业代码签名。

## 内测状态

账号、隔离、授权和备份恢复已检查；真实双机远控、剪贴板、终端和虚拟屏仍待联测。直连失败时不自动使用中转。解绑不会终止已建立的会话；完整撤销需在被控端断开并更换口令或停止服务。管理器和安装器暂未代码签名。

## 构建

服务端使用 Node.js 24，无第三方运行依赖。设置 MASTER_KEY 为 32 字节随机密钥的十六进制值，运行 npm start；可通过 PUBLIC_ORIGIN、RENDEZVOUS、RENDEZVOUS_KEY、DATA_DIR 配置自己的部署。npm test 运行接口测试，npm run check 检查语法。

在 Windows PowerShell 中先运行 `./scripts/prepare-engine.ps1`，下载并校验固定版本的官方引擎；再运行 `./client/build.ps1` 编译 Windows 管理器并执行自测。构建脚本使用 Windows 自带的 .NET Framework C# 编译器，不要求安装 .NET SDK。将 client/service.config.example 复制到可执行文件旁并命名为 service.config，填写自己的 HTTPS 服务地址。安装 Inno Setup 6.5+ 后，编译 client/installer.iss 生成中文安装器。没有 service.config 且未设置 REMOTE_LINK_SERVER 时无法连接服务。

普通开发与构建可直接使用仓库中的更新公钥，无需发布私钥。只有自建独立发布频道时，才需先备份并移除 client/update-public-key.xml，再运行 `./client/sign-release.ps1 -Initialize` 生成自己的密钥。私钥以 Windows DPAPI 加密保存在项目外；首次安装使用自己公钥构建的客户端。已发布频道必须保留原发布密钥，不得随意轮换公钥；丢失原密钥将无法向已有客户端发布可信更新。正式构建后运行 client/sign-release.ps1，生成带版本号的安装包和签名元数据 latest.json，先上传安装包再发布元数据。发布端私钥不上传服务器或源码包。更新服务从 DOWNLOAD_DIR 读取 latest.json 和安装包。

远控服务与虚拟显示驱动只在使用者主动配置时请求管理员权限。关闭或卸载管理器不会自动卸载远控引擎服务。

## 开源许可

采用 AGPL-3.0，包含未修改的 RustDesk 引擎。完整许可证、组件版本、来源与署名见 LICENSE.txt、THIRD-PARTY.md。官方引擎、客户端和服务端的精确源码提交及子模块提交均列在组件清单中；[最新版本与完整源码包](https://github.com/Gusuhanfeng/lanfan-remote/releases/latest)另外提供本项目和匹配上游源码。产品网页的开源入口仅指向本仓库；必要的第三方许可、来源和署名保留。本仓库不包含生产运维文件、凭证、用户数据或实际服务地址。

## 协作

文件和目录名称使用英文，说明可用中文。提交前执行 `npm test` 与 `npm run check`；改动 Windows 客户端时还应执行原生构建与自测。不要将配置、数据库、发布私钥或真实用户信息写进 Issue、提交和日志。提交 PR 时说明改动行为、验证结果及未验证的场景；测试样例不得当作真实双机远控验收。

每次产品发布同步官网服务器、GitHub Releases 和软件内更新，三个入口使用同一份安装包，并核对版本、文件大小与 SHA-256。完整发布约定见 [AGENTS.md](AGENTS.md)。源码提交不会自动触发部署；纯文档变更不重建安装包。
