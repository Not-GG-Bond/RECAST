# Third-party notices

The Gemini, OpenAI and Jimeng vector marks are bundled from LobeHub's lobe-icons under the MIT license. The original SVGs, source URLs and license are included in `web/vendor/model-logos/`. Model icons render locally from `web/model-logos.css` without requesting a remote asset. Brand names and marks belong to their respective owners and identify the selected model provider.

The chat window bundles markdown-it 14.1.0 (MIT licensed) for local Markdown parsing. Its license is included as `web/vendor/markdown-it-LICENSE.txt`. Model HTML is disabled; parsed output is copied through a DOM allowlist before display.

Microsoft Edge WebView2 SDK 1.0.2903.40 runtime loader and managed assemblies are redistributed under Microsoft's WebView2 SDK license. License text is included as `WebView2-LICENSE.txt` in the binary package. These files do not contain the WebView2 browser Runtime. A build with an explicitly supplied Microsoft Fixed Version Runtime includes it separately in `WebView2Runtime/`, with `WebView2-Runtime-LICENSE.txt` and `webview-runtime-components.json`. A package without that directory requires an installed Runtime. The SDK license is not used as a substitute for Runtime redistribution terms.

The native plugin registration and automation ABI follow the public Adobe Photoshop SDK. Adobe SDK source is used only as build reference; no Adobe SDK implementation source is included in the runtime package. Photoshop is a trademark of Adobe. This project is not affiliated with Adobe or Microsoft.

The portable build uses Zig 0.14.1 (MIT licensed) and its bundled LLVM/MinGW toolchain. It is a build-time dependency and is not distributed in the plugin package.

The optional Flowith image channel bundles Flowith Canvas Cowork CLI d59d24a under the MIT License, Copyright (c) 2026 Flowith AI. Its license is included in `flowith-cowork/LICENSE`.

The optional Flowith image channel bundles the official Node.js Windows runtime used to execute Canvas Cowork. Node.js licensing and bundled third-party notices are included in `Node-LICENSE.txt`.
