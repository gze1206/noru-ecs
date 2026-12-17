namespace Noru.Ecs;

/// <summary>생성할 월드 이미지 타입 목록에 컴포넌트와 안정 이름을 선언한다.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class WorldImageComponentAttribute : Attribute
{
    /// <summary>컴포넌트 형식, 안정 이름, 값 저장 여부를 지정한다.</summary>
    public WorldImageComponentAttribute(Type componentType, string stableName, bool saveValues = true)
    {
        ComponentType = componentType;
        StableName = stableName;
        SaveValues = saveValues;
    }

    /// <summary>컴포넌트 형식이다.</summary>
    public Type ComponentType { get; }

    /// <summary>월드 이미지에 기록할 안정 이름이다.</summary>
    public string StableName { get; }

    /// <summary>참이면 값을 저장하고 거짓이면 구성만 저장한다.</summary>
    public bool SaveValues { get; }
}
