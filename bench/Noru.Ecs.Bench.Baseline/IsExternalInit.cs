#if NETSTANDARD2_1
// netstandard2.1에는 init 접근자용 마커 형식이 없어 직접 둔다. 내부 형식이라 공개 API에 나타나지 않는다.
namespace System.Runtime.CompilerServices;

internal static class IsExternalInit { }
#endif
