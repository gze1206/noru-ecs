#!/usr/bin/env python3
"""사전에 수집한 쌍별 라운드를 검증하고 비율과 잡음 경계를 계산한다.

이 도구는 측정하지 않으며 기기, 사전 등록, 원시 표본의 진위를 확인하지 않는다.
"""
import argparse
import json
import math
import statistics
import sys


def _number(value, field):
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError(f"{field}: 숫자가 필요하다")
    try:
        number = float(value)
    except (OverflowError, ValueError) as error:
        raise ValueError(f"{field}: 유한한 값이 필요하다") from error
    if not math.isfinite(number) or number <= 0:
        raise ValueError(f"{field}: 양의 유한한 값이 필요하다")
    return number


def _rounds(data, field):
    if not isinstance(data, list) or len(data) < 5:
        raise ValueError(f"{field}: 최소 다섯 쌍이 필요하다")
    rows = []
    order = None
    for index, pair in enumerate(data):
        if not isinstance(pair, dict) or set(pair) != {"order", "reference", "candidate"}:
            raise ValueError(f"{field}[{index}]: order, reference, candidate가 필요하다")
        current = pair["order"]
        if current not in ("AB", "BA") or (order is not None and current != order):
            raise ValueError(f"{field}[{index}]: 전체 실행 순서는 ABAB 또는 BABA여야 한다")
        order = current
        rows.append((_number(pair["reference"], field), _number(pair["candidate"], field)))
    return rows


def evaluate(data):
    """A/A와 A/B 표본을 보존하며 타당성 검사 및 비율을 계산한다."""
    if not isinstance(data, dict) or set(data) != {"target", "initial_rounds", "aa", "ab"}:
        raise ValueError("target, initial_rounds, aa, ab가 필요하다")
    initial = data["initial_rounds"]
    if isinstance(initial, bool) or not isinstance(initial, int) or initial < 5:
        raise ValueError("initial_rounds: 최소 다섯 라운드의 정수가 필요하다")
    target = _number(data["target"], "target")
    if target < 1.05:
        raise ValueError("target: 최소 1.05가 필요하다")
    aa, ab = _rounds(data["aa"], "aa"), _rounds(data["ab"], "ab")
    if len(aa) != len(ab):
        raise ValueError("A/A와 A/B의 라운드 수가 달라 재등록이나 추가 표본 확인이 필요하다")
    if len(ab) not in (initial, 2 * initial):
        raise ValueError("라운드 수는 초기 계획 또는 초기 계획의 두 배여야 한다")
    noise = abs(statistics.median(b for _, b in aa) / statistics.median(a for a, _ in aa) - 1)
    ratio = statistics.median(b for _, b in ab) / statistics.median(a for a, _ in ab)
    if not math.isfinite(noise) or not math.isfinite(ratio):
        raise ValueError("비율이 유한하지 않다")
    if noise > target - 1:
        status = "more_rounds" if len(ab) < 2 * initial else "inconclusive"
    else:
        status = "below_target" if ratio <= target else "above_target"
    return {"status": status, "rounds": len(ab), "target": target, "ratio": ratio,
            "noise": noise, "claim_threshold": max(noise, 0.05)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", help="A/A와 A/B 라운드 JSON 파일")
    args = parser.parse_args()
    try:
        with open(args.input, encoding="utf-8") as source:
            data = json.load(source)
        print(json.dumps(evaluate(data), ensure_ascii=False, allow_nan=False, indent=2))
    except (OSError, ValueError, TypeError) as error:
        print(f"오류: {error}", file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
