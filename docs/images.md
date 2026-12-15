# Images

How the image decoder reaches past its library, which the comment in `ImageDecoder.cs` names rather than repeats.

## Sixteen-bit images

`ImageDecoder.DecodeSixteenBit` calls stb_image's `stbi__load_and_postprocess_16bit` directly, because `ImageResult` has no 16-bit form. The buffer it returns was taken by `CRuntime.malloc` through `Marshal.AllocHGlobal`, so it is released with `Marshal.FreeHGlobal`.
