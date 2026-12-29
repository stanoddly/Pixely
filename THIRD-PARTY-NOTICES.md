# Third-Party Notices

Pixely depends on the build-time [`SlangDxcBundle.Toolchain`](https://www.nuget.org/packages/SlangDxcBundle.Toolchain) project SDK produced by [`stanoddly/slang-dxc-bundle`](https://github.com/stanoddly/slang-dxc-bundle), which restores one `SlangDxcBundle.Toolchain.<rid>` package for the build host. Their binaries and third-party components are distributed under their respective licenses, not under Pixely's MIT license.

The complete license and notice files supplied with each distribution are retained in the platform package under:

```text
tools/slang/<platform>/LICENSE
tools/slang/<platform>/LICENSES/
```

This includes the Slang license, identified by the distribution as `Apache-2.0 WITH LLVM-exception`, the DirectX Shader Compiler license, and the third-party notices and license texts applicable to their bundled components.

## MikkTSpace

`src/Pixely.Models/Gltf/TangentGenerator.cs`, compiled into `Pixely.Models.dll`, is a C# port of [`mikktspace.c`](https://github.com/mmikk/MikkTSpace), altered from the original:

```text
Copyright (C) 2011 by Morten S. Mikkelsen

This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not
   claim that you wrote the original software. If you use this software
   in a product, an acknowledgment in the product documentation would be
   appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.
```
