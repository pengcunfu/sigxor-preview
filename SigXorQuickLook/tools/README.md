# tools/ffmpeg.exe

内置视频转码兜底工具，用于把 WebView2（Chromium）无法直接解码的视频（HEVC MOV、MKV、AVI、WMV 等）
转成 H.264 + AAC 的 MP4 后预览。

- 版本：FFmpeg 8.0.1 源码精简构建（`--disable-everything` 只保留预览所需组件）
- 许可：LGPL v2.1 或更高版本（未启用 `--enable-gpl` / `--enable-version3`），完整许可见 `LICENSE-ffmpeg.txt`
- 源码：<https://ffmpeg.org/releases/ffmpeg-8.0.1.tar.xz>
- 编码器：`h264_mf`（Windows Media Foundation 自带 H.264 编码器）+ 原生 `aac`，不依赖 x264 等 GPL 组件
- 产物：约 12 MB 的静态可执行文件，仅依赖 Windows 系统 DLL（无 libgcc / libwinpthread 依赖）
- 嵌入方式：`SigXorQuickLook.csproj` 以 `EmbeddedResource` 打进单文件 exe；首次转码时解压到
  `文档\FNSoftware\SigXorQuickLook\Tools\ffmpeg-{内容指纹}\ffmpeg.exe`

## 构建参数（MinGW-w64 gcc 15.2 + nasm 2.16，Git Bash 中运行）

```sh
./configure \
  --target-os=mingw32 --arch=x86_64 --cross-prefix=x86_64-w64-mingw32- \
  --cc=x86_64-w64-mingw32-gcc --cxx=x86_64-w64-mingw32-g++ --ld=x86_64-w64-mingw32-gcc \
  --ar=x86_64-w64-mingw32-gcc-ar --ranlib=x86_64-w64-mingw32-gcc-ranlib \
  --nm=x86_64-w64-mingw32-gcc-nm --strip=x86_64-w64-mingw32-strip --windres=windres \
  --extra-ldflags="-static" --prefix=/tmp/ffbuild/out --enable-cross-compile \
  --disable-everything --disable-doc --disable-debug --disable-network \
  --disable-avdevice --disable-programs --enable-ffmpeg \
  --enable-avcodec --enable-avformat --enable-avutil --enable-swscale --enable-swresample --enable-avfilter \
  --enable-d3d11va \
  --disable-alsa --disable-appkit --disable-avfoundation --disable-bzlib --disable-coreimage \
  --disable-iconv --disable-libxcb --disable-lzma --disable-metal --disable-sndio --disable-openssl \
  --disable-sdl2 --disable-xlib --disable-zlib \
  --disable-amf --disable-audiotoolbox --disable-cuda --disable-cuda-llvm --disable-cuvid \
  --disable-d3d12va --disable-dxva2 --disable-ffnvcodec --disable-libdrm --disable-nvdec \
  --disable-nvenc --disable-v4l2-m2m --disable-vaapi --disable-vdpau --disable-videotoolbox \
  --disable-vulkan --disable-mediacodec --disable-ohcodec \
  --enable-protocol=file \
  --enable-demuxer=mov,matroska,avi,asf,mpegts,mpegps,ogg,flv,aac,mp3,wav,flac,aiff,mpegvideo \
  --enable-decoder=hevc,h264,vp8,vp9,av1,mpeg4,mpeg2video,mpeg1video,vc1,wmv3,wmv2,wmapro,wmav2,wmav1,prores,mjpeg,h263,theora,rawvideo,aac,mp3,ac3,eac3,flac,vorbis,opus,alac,adpcm_ms,adpcm_ima_wav,pcm_s16le,pcm_s24le,pcm_f32le,pcm_s16be,pcm_u8 \
  --enable-encoder=h264_mf,aac \
  --enable-parser=hevc,h264,aac,mpeg4video,mpegvideo,vp9,av1,mjpeg,flac,opus,vorbis \
  --enable-bsf=aac_adtstoasc,extract_extradata,h264_mp4toannexb,hevc_mp4toannexb \
  --enable-muxer=mp4,mov \
  --enable-filter=scale,transpose,format,aresample \
  --enable-mediafoundation
make -j
strip ffmpeg.exe
```

注意事项：

- 不要加 `--disable-autodetect`：它会连 `--enable-d3d11va` 一起覆盖为禁用，而 `h264_mf` 编译依赖 D3D11 头文件。
- 响应文件（`@*.objs`）在个别 MinGW `ar` 上会失效，可先手动执行 `make -n` 输出的 `echo ... > lib*.a.objs` 与 `ar rcD ... @...objs`，再重跑 `make`。
- 参数里用 `-stats` 而不是 `-progress pipe:1`，因为精简构建未启用 `pipe` 协议，进度从 stderr 的 `time=HH:MM:SS.xx` 解析。

联调时可用环境变量 `SIGXORQUICKLOOK_FFMPEG` 指向任意 ffmpeg 可执行文件（例如系统完整版）。
