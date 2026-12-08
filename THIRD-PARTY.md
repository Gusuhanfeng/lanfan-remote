# Third-party components

- Inno Setup Simplified Chinese translation: https://github.com/jrsoftware/issrc/blob/main/Files/Languages/ChineseSimplified.isl
  - Included at `client/languages/ChineseSimplified.isl`, downloaded 2026-12-08. Original translator notices retained.
  - SHA256: `e0b0b350e2245f3c5e65586dfe43d574f6e7f06f2261149aba284954b3fc9a8d`.

- RustDesk client 1.5.4: https://github.com/rustdesk/rustdesk/releases/tag/1.5.4
  - Source commit: `244a2dc3e66453747902824b618f5a73dfd17d80`.
  - `libs/hbb_common`: `4aa4ed26519b15ede45ca3fa5b955c687b4cd3ae`.
  - Windows official x64 exe SHA256: `9661a978cf138453dfffd6db3140fd5a8775a66c98bc676d247db576388673e0`.
  - Authenticode validation on build machine: Valid, publisher Purslane. Manager itself is unsigned.
- RustDesk server OSS 1.1.16: https://github.com/rustdesk/rustdesk-server/releases/tag/1.1.16
  - Source commit: `73523b31cfd25d77dee862e6fc9f5e1fb5e485ef`.
  - `libs/hbb_common`: `83419b6549636ee39dacef7776c473f5802e08d6`.
  - Official linux-amd64 zip SHA256: `0565c41affe6c3f409b0bddfaf5a24ccbf3f64f5f8e3fec250b69a0d5f6bdbcf`.
  - Only hbbs is deployed. hbbr is not installed or launched.
- Source libraries and notices retained in upstream directories in the source download. Further build dependencies follow the original Cargo/Flutter manifests and upstream build instructions.

RemoteLink server and native account manager are original additions distributed under AGPL-3.0. RustDesk source is unmodified. The upstream client source contains the remote, clipboard, terminal and virtual-display implementations. Do not claim this manager replaces those implementations or that a fixture proves a real desktop connection.
