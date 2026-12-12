/* The game calls LZ4 through the names of LWJGL's Java bindings. This forwards them to the system's real LZ4,
   for the Linux lab copies of the game (the Windows install ships only the Windows build of this library). */
int LZ4_compressBound(int inputSize);
int LZ4_compress_default(const char* src, char* dst, int srcSize, int dstCapacity);
int LZ4_decompress_safe(const char* src, char* dst, int compressedSize, int dstCapacity);

int Java_org_lwjgl_util_lz4_LZ4_LZ4_1compressBound(void* env, void* clazz, int inputSize) { return LZ4_compressBound(inputSize); }
int Java_org_lwjgl_util_lz4_LZ4_nLZ4_1compress_1default(void* env, void* clazz, const char* src, char* dst, int srcSize, int dstCapacity) { return LZ4_compress_default(src, dst, srcSize, dstCapacity); }
int Java_org_lwjgl_util_lz4_LZ4_nLZ4_1decompress_1safe(void* env, void* clazz, const char* src, char* dst, int compressedSize, int dstCapacity) { return LZ4_decompress_safe(src, dst, compressedSize, dstCapacity); }
