using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Noru.Ecs.Generators;

// 증분 파이프라인의 값 모델. 심볼·구문 노드·Location을 담지 않고 문자열과 수만 담아 값 비교가 되게 한다.
// (심볼이나 SyntaxTree를 담으면 편집마다 다른 값이 되어 캐시가 무효가 된다.)

/// <summary>원소 단위로 비교하는 불변 배열.</summary>
internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T> where T : IEquatable<T>
{
    private readonly T[]? items;
    public EquatableArray(T[] items) => this.items = items;
    public static EquatableArray<T> From(IEnumerable<T> source) => new(new List<T>(source).ToArray());
    public int Length => items?.Length ?? 0;
    public T this[int index] => items![index];

    public bool Equals(EquatableArray<T> other)
    {
        var a = items ?? Array.Empty<T>();
        var b = other.items ?? Array.Empty<T>();
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (!a[i].Equals(b[i])) return false;
        return true;
    }
    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);
    public override int GetHashCode()
    {
        int h = 17;
        if (items != null) foreach (var x in items) h = h * 31 + x.GetHashCode();
        return h;
    }
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)(items ?? Array.Empty<T>())).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>진단 위치. Location 대신 경로와 구간만 담는다.</summary>
internal readonly record struct LocationInfo(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    public static LocationInfo From(Location location)
    {
        var line = location.GetLineSpan();
        return new LocationInfo(line.Path ?? string.Empty, location.SourceSpan, line.Span);
    }
    public Location ToLocation() => Location.Create(FilePath, Span, LineSpan);
}

internal readonly record struct DiagnosticInfo(string Id, LocationInfo Location, EquatableArray<string> Args);

internal enum ParameterKind { Component, Entity, Extra }

/// <summary>시스템 메서드의 매개변수 하나. TypeName은 global:: 정규 이름이다.</summary>
internal readonly record struct ParameterModel(ParameterKind Kind, string TypeName, string Name, bool ReadOnly, int ComponentIndex);

/// <summary>담는 형식 하나(바깥부터). Keyword 예: "static partial class", "partial struct", "partial record".</summary>
internal readonly record struct ContainerModel(string Keyword, string Name);

/// <summary>[EachSystem] 메서드 하나의 분석 결과. Valid가 false면 Diagnostics만 의미가 있다.</summary>
internal sealed record SystemModel(
    string TypeKey,
    string? Namespace,
    EquatableArray<ContainerModel> Containers,
    string MethodName,
    string RunName,
    bool Extension,
    bool Public,
    EquatableArray<ParameterModel> Parameters,
    EquatableArray<string> Components,
    string? Without,
    bool RunNameTaken,
    LocationInfo Location,
    EquatableArray<DiagnosticInfo> Diagnostics)
{
    public bool Valid
    {
        get
        {
            foreach (var d in Diagnostics) if (Descriptors.IsError(d.Id)) return false;
            return true;
        }
    }
}
