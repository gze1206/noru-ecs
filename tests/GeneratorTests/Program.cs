// 소스 생성기 시험 러너. 실패가 하나라도 있으면 종료 코드 1이다.
var tests = GeneratorUnitTests.All().Concat(WorldImageGeneratorTests.All()).Concat(GenRuntime.RuntimeTests.All()).ToArray();
int failed = 0;
foreach (var (name, test) in tests)
{
    try { test(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
}
Console.WriteLine($"{tests.Length - failed} passed; {failed} failed");
return failed == 0 ? 0 : 1;
