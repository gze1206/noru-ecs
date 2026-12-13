# 소스 생성기 적용과 디버깅

README의 [시스템 작성](../README.md#시스템-작성) 절이 사용법·지원 시그니처·진단을 다룬다. 생성기 문서는 다음을 적는다: 생성기를 프로젝트에 붙이는 방법(패키지 배치, 프로젝트 참조, 엔진별 방법), 생성 코드를 보는 방법, 형태를 정한 근거. 성능 수치는 [`perf/step-4-generator-2026-11-24.md`](perf/step-4-generator-2026-11-24.md)에 있다.

## 구조

| 조각 | 위치 | 역할 |
|---|---|---|
| `EachSystemAttribute` | `src/Noru.Ecs`(라이브러리 본체) | 시스템 메서드 표시. 런타임에는 아무 일도 하지 않고 리플렉션으로 읽지 않는다 |
| `Noru.Ecs.Generators.dll` | `src/Noru.Ecs.Generators` | `IIncrementalGenerator`. `netstandard2.0`, `Microsoft.CodeAnalysis.CSharp` 4.3.0 참조 |

생성기는 라이브러리를 참조하지 않는다. 생성기는 특성을 이름(`Noru.Ecs.EachSystemAttribute`)으로 찾는다. 소비 프로젝트는 라이브러리를 일반 참조로, 생성기를 분석기로 붙인다.

Roslyn 판을 4.3.0으로 고른 근거: 4.3.0은 `ForAttributeWithMetadataName`이 들어온 가장 낮은 판이다. 4.3.0은 Unity 6 문서가 요구하는 판("Your source generator must use Microsoft.CodeAnalysis.Csharp 4.3 to work with Unity.")과 같다. 생성기는 더 새 컴파일러(.NET 11 SDK)에서도 그대로 돈다. 시험 프로젝트가 생성기를 .NET 11 SDK 컴파일러에서 분석기로 돌린다(`tests/GeneratorTests`). 단위 시험은 4.3.0 API로 생성기를 돌린다.

## 붙이는 방법 두 가지

### NuGet 패키지 (`analyzers/dotnet/cs`)

`dotnet pack src/Noru.Ecs -c Release`가 만드는 `Noru.Ecs` 패키지 하나에 라이브러리와 생성기가 모두 들어 있다.

```
lib/net11.0/Noru.Ecs.dll            ← 특성과 런타임
lib/netstandard2.1/Noru.Ecs.dll
analyzers/dotnet/cs/Noru.Ecs.Generators.dll   ← 생성기(C# 프로젝트에서만 로드)
```

소비 프로젝트는 `<PackageReference Include="Noru.Ecs" Version="…" />` 하나만 쓴다. NuGet이 `analyzers/dotnet/cs/`의 DLL을 C# 컴파일러 분석기로 넘긴다(NuGet 규칙: `analyzers/{framework}/{language}/`, framework는 `dotnet`만 유효, `cs`면 C# 프로젝트에만 로드. <https://learn.microsoft.com/en-us/nuget/guides/analyzers-conventions>). 생성기는 패키지 의존성으로 나타나지 않는다.

확인: 작업자는 로컬 피드에 만든 nupkg를 임시 콘솔 프로젝트(net11.0)에서 `PackageReference`로 받았다. 작업자는 `[EachSystem]` 메서드의 `world.RunMove(dt)`를 불러 값이 바뀌는 것을 봤다(2026-11-24).

라이브러리 프로젝트(`src/Noru.Ecs/Noru.Ecs.csproj`)는 생성기를 `ReferenceOutputAssembly="false"`로 참조해 빌드 순서만 맞춘다. 라이브러리 프로젝트는 생성기 DLL을 `PackagePath="analyzers/dotnet/cs"`로 넣는다. 라이브러리 자체는 생성기를 쓰지 않는다.

### 프로젝트 참조 (`OutputItemType="Analyzer"`)

submodule(예: 소비 프로젝트의 `libraries/noru-ecs`)이나 같은 저장소에서 소스로 참조할 때는 다음처럼 쓴다:

```xml
<ItemGroup>
  <ProjectReference Include="path/to/noru-ecs/src/Noru.Ecs/Noru.Ecs.csproj" />
  <ProjectReference Include="path/to/noru-ecs/src/Noru.Ecs.Generators/Noru.Ecs.Generators.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
</ItemGroup>
```

`ReferenceOutputAssembly="false"`는 생성기 DLL을 실행 파일 참조에 넣지 않는다(생성기는 컴파일러 안에서만 돈다). 저장소의 `bench/Noru.Ecs.Bench.Scenarios`와 `tests/GeneratorTests`가 프로젝트 참조 방식을 쓴다(시험 프로젝트는 생성기 형식을 직접 쓰려고 `ReferenceOutputAssembly="true"`).

## 엔진별 적용

| 환경 | 방법 | 확인 상태 |
|---|---|---|
| 일반 .NET(SDK 스타일 csproj) | 위 두 방법 그대로 | **확인함.** NuGet(임시 콘솔), 프로젝트 참조(벤치·시험 프로젝트), .NET 11 SDK |
| Unity 6(6000.0) | 아래 Unity 절 | **문서로 확인, 실제 Unity에서는 확인 못 함**(이 기계에 Unity 없음) |
| Unity 2022.3 이하 | 지원 못 함 | **문서로 확인.** 2022.3 문서는 "must use Microsoft.CodeAnalysis 3.8"이라 4.x 증분 생성기가 로드되지 않는다. 손으로 쓴 `Each().Chunks()` 루프를 쓴다 |
| Godot 4(.NET) | csproj에 `PackageReference` 또는 분석기 `ProjectReference` | **부분 확인.** 문서: Godot이 `.csproj`를 만들고 .NET SDK가 필요하며, NuGet 패키지는 "adding the package reference in the `.csproj` file"로 붙인다(<https://docs.godotengine.org/en/stable/tutorials/scripting/c_sharp/c_sharp_basics.html>). 분석기·소스 생성기 언급은 문서에서 찾지 못했고 실제 Godot 빌드는 확인 못 함. `netstandard2.1` 라이브러리를 쓴다(README 지원 타깃) |
| Stride | 게임 프로젝트 csproj에 같은 방식 | **부분 확인.** 문서: "a Stride project package is a standard C# project"(<https://doc.stride3d.net/latest/en/manual/files-and-folders/project-structure.html>). NuGet·분석기 지원을 명시한 문서는 찾지 못했고 실제 Stride 빌드는 확인 못 함 |
| MonoGame | `dotnet new monogame` 프로젝트 csproj에 같은 방식 | **부분 확인.** 문서: 프로젝트를 `dotnet new monogame …`으로 만들고 `dotnet restore`로 NuGet을 복원한다(<https://docs.monogame.net/articles/tutorials/getting_started/03_creating_a_project/index.html>). 분석기 언급은 없고 실제 MonoGame 빌드는 확인 못 함 |

작업자가 일반 .NET에서 확인한 사실은 다음과 같다: SDK 스타일 csproj를 .NET SDK(MSBuild)로 빌드하는 환경이면 분석기는 Roslyn 규칙대로 붙는다. Godot·Stride·MonoGame이 SDK 스타일 빌드 환경이라는 근거는 엔진별 적용 표의 문서 인용까지다. 작업자는 각 엔진의 실제 빌드에서 생성 코드가 나오는지 확인하지 못했다.

### Unity 6

출처: Unity 6000.0 매뉴얼 "Install and use an existing analyzer or source generator"(<https://docs.unity.com/en-us/engine/6000.0/manual/programming-environment/script-compilation/roslyn-analyzers/install-existing-analyzer>), "Create and use a source generator", "Analyzer scope and diagnostics", "C# compiler".

1. 사용자는 `Noru.Ecs.dll`(`lib/netstandard2.1/`)을 일반 플러그인으로 `Assets` 아래에 둔다.
2. 사용자는 `Noru.Ecs.Generators.dll`(패키지의 `analyzers/dotnet/cs/`)을 `Assets` 아래 폴더에 둔다. Unity는 NuGet으로 분석기를 직접 설치하지 않는다("Unity doesn't support the installation of Roslyn Analyzers or source generators through NuGet directly", 2022.3 문서). 그래서 사용자는 DLL을 꺼내 복사한다.
3. 사용자는 생성기 DLL의 Plugin Inspector에서 **Select platforms for plugin**의 **Any Platform**을 끄고, **Include Platforms**의 **Editor**와 **Standalone**을 끈다(런타임 플러그인으로 들어가지 않게).
4. 사용자는 에셋 라벨 `RoslynAnalyzer`를 붙인다(대소문자까지 정확히: "This label must exactly match the example and is case sensitive").
5. 범위: 생성기 DLL을 `Assets` 루트(asmdef 없는 곳)에 두면 생성기는 미리 정의된 어셈블리(Assembly-CSharp 등)에 적용된다. asmdef 폴더 안에 두면 생성기는 asmdef 어셈블리와 asmdef 어셈블리를 참조하는 어셈블리에만 적용된다. 시스템 코드가 asmdef 안에 있으면 사용자는 생성기 DLL을 시스템 코드의 asmdef 폴더(또는 시스템 코드의 asmdef가 참조하는 asmdef)에 둔다.

Unity 6의 C# 언어 판은 C# 9.0이다(매뉴얼 "C# compiler"). 생성 코드는 블록 `namespace`, `#nullable`, `in`/`ref` 인자만 쓴다. 생성 코드는 C# 10 이상 문법(파일 범위 namespace, global using, 원시 문자열, 제네릭 특성)을 쓰지 않는다. 단위 시험이 입력과 생성 코드를 `LanguageVersion.CSharp9`로 컴파일해 C# 9 호환을 확인한다. 같은 이유로 제외 필터는 제네릭 특성(`[Without<T>]`, C# 11)이 아니라 `typeof`를 받는 속성이다.

확인 못 함: 실제 Unity 6 편집기에서 생성기 DLL이 로드되고 `Run…`이 생기는지. 작업 기계에 Unity가 없다.

## 생성 코드 보기와 디버깅

생성 코드는 컴파일러 메모리 안에만 있다. 생성 코드를 파일로 보려면 사용자는 소비 프로젝트에 다음을 넣는다.

```xml
<PropertyGroup>
  <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
  <!-- 선택: 기본은 $(IntermediateOutputPath)generated. 다른 곳에 두려면 -->
  <!-- <CompilerGeneratedFilesOutputPath>Generated</CompilerGeneratedFilesOutputPath> -->
</PropertyGroup>
```

빌드하면 `obj/<구성>/<TFM>/generated/Noru.Ecs.Generators/Noru.Ecs.Generators.EachSystemGenerator/<네임스페이스>.<형식>.EachSystems.g.cs`가 생긴다. 실제 경로 예(저장소 시험 프로젝트, 2026-11-24 확인): `tests/GeneratorTests/obj/Release/net11.0/generated/Noru.Ecs.Generators/Noru.Ecs.Generators.EachSystemGenerator/GenRuntime.Systems.EachSystems.g.cs`.

- 생성 파일은 형식마다 하나다. 각 생성 파일에는 파일이 맡은 형식의 `[EachSystem]` 메서드가 소스 위치 순서로 들어 있다. 생성기는 4칸 들여쓰기로 포맷한다. 사람이 생성 파일을 읽고 중단점을 걸 수 있다(Visual Studio·Rider는 출력 파일이 없어도 분석기 노드에서 생성 파일을 연다).
- `CompilerGeneratedFilesOutputPath`를 `obj` 밖(예: `Generated`)으로 두면 사용자는 `<Compile Remove="Generated/**" />`를 함께 둔다. 그래야 출력한 생성 파일이 다시 컴파일 입력으로 잡히지 않는다.
- 작업자는 속성 이름과 기본 경로를 실제 경로 예의 실험으로 확인했다(Roslyn 문서 페이지에서는 찾지 못했다).
- 진단(`NORU001`…)은 빌드 출력과 IDE 오류 목록에 나온다. 진단 위치는 시스템 메서드 이름, 문제 매개변수, 특성 중 하나다.

## 형태를 정한 근거

- **특성 이름 `EachSystem`, 생성 메서드 `Run{메서드 이름}`**: 코디네이터 요청의 제안 형태 그대로다. `Each`는 같은 조건의 `World.Each`와의 대응을 드러낸다.
- **확장 메서드 여부**: C#은 확장 메서드를 최상위 비제네릭 static class에만 허용한다. 담는 형식이 최상위 비제네릭 static class면 생성기는 `world.RunMove(dt)` 확장 메서드를 만든다. 다른 형식(중첩 형식, static이 아닌 class·struct·record)이면 생성기는 `Systems.RunMove(world, dt)` 일반 정적 메서드를 만든다. 작성자는 같은 이름 규칙을 유지하려고 다른 이름을 만들지 않았다.
- **접근성**: 시스템 메서드가 `public`이면 `public`, 아니면 `internal`. 시스템 메서드는 흔히 private이다. 그러나 같은 어셈블리의 루프·스케줄러가 `Run…`을 불러야 한다. 그래서 생성기는 public이 아닌 시스템 메서드의 `Run…`을 internal로 올린다. 외부 어셈블리에 내보내려면 사용자는 시스템 메서드를 public으로 쓴다.
- **제외 필터 `[EachSystem(Without = typeof(Dead))]`, 제외 1개, 그때 컴포넌트 최대 2개**: 대응하는 `World.EachWithout<T, TExclude>`, `EachWithout<T1, T2, TExclude>`가 제외 1개·컴포넌트 최대 2개 조합만 제공한다(README "의도적으로 제공하지 않는 것": 제외 2개 이상 query). 생성 코드는 공개 API만 쓴다. 그래서 더 넓은 조합은 라이브러리 API를 먼저 넓혀야 한다. 제네릭 특성 `[Without<T>]`는 C# 11이라 Unity(C# 9)에서 못 쓴다. 별도 특성보다 한 특성의 속성 하나가 "같은 query"를 한 곳에 둔다.
- **매개변수 규칙(`ref`/`in` = 컴포넌트)**: 생성기는 위치가 아니라 한정자로 컴포넌트를 가린다. `float dt` 같은 값 인자와 struct 컴포넌트를 형식만으로 구별할 수 없기 때문이다. 값 매개변수가 컴포넌트 앞이나 사이에 오면 NORU004다. 마지막 컴포넌트 뒤의 값 struct(예: 실수로 `Velocity v`)는 추가 인자가 되어 `Run…` 시그니처에 나타난다. 그래서 호출부에서 인자 누락 오류(CS7036)로 드러난다.
- **진단 문구 영어**: 라이브러리의 예외 메시지가 영어다. README 표가 한국어 설명을 준다.
