namespace Noru.Ecs;

/// <summary>
/// 정적 메서드 하나를 "엔티티마다 한 번 도는 시스템"으로 표시한다. 소스 생성기(Noru.Ecs.Generators)가 같은 partial 형식에
/// <c>Run{메서드 이름}</c> 메서드를 만들고, 그 메서드가 <c>world.Each&lt;...&gt;().Chunks()</c> 구간 루프로 이 메서드를 부른다.
/// </summary>
/// <remarks>
/// <para>매개변수 규칙: <c>ref T</c>(읽기·쓰기)와 <c>in T</c>(읽기 전용)가 컴포넌트이고 1~4개다(<see cref="Without"/>를 쓰면 1~2개).
/// 값으로 받는 <see cref="Entity"/> 하나는 현재 엔티티 핸들로 채운다(위치 자유). 나머지 값 매개변수(예: <c>float dt</c>,
/// <see cref="CommandBuffer"/>)는 마지막 컴포넌트 뒤에 두고, 생성된 <c>Run…</c>의 매개변수로 같은 순서로 그대로 넘긴다.</para>
/// <para>메서드는 static이고 void를 돌려주며 제네릭이 아니어야 하고, 담는 형식(바깥 형식 포함)은 partial이어야 한다.
/// 어긋나면 NORU001~NORU013 진단을 낸다(README "시스템 작성").</para>
/// <para>생성기가 없으면 이 특성은 아무 일도 하지 않는다. 런타임 리플렉션으로 읽지 않는다.</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class EachSystemAttribute : Attribute
{
    /// <summary>
    /// 이 컴포넌트를 가진 엔티티는 건너뛴다(<see cref="World.EachWithout{T, TExclude}"/>,
    /// <see cref="World.EachWithout{T1, T2, TExclude}"/>와 같은 조건). 지정하면 컴포넌트 매개변수는 1~2개여야 한다. 기본값 null은 제외 없음이다.
    /// </summary>
    public Type? Without { get; set; }
}
