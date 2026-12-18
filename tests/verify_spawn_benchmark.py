"""실제 BenchmarkDotNet Spawn 비교의 발견과 실행 결과를 확인한다."""

import json
import pathlib
import subprocess
import tempfile


def main():
    root = pathlib.Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory(prefix="noru-spawn-bench-") as directory:
        command = [
            "mise", "exec", "dotnet@11", "--", "dotnet", "run", "-c", "Release",
            "--project", "bench/Noru.Ecs.Bench", "--", "--filter",
            "*SpawnBaselineComparison*", "--outliers", "DontRemove", "--artifacts", directory,
        ]
        result = subprocess.run(command, cwd=root, capture_output=True, text=True,
                                encoding="utf-8", errors="replace", timeout=300)
        if result.returncode:
            raise RuntimeError(f"benchmark process failed: {result.returncode}\n{result.stdout}\n{result.stderr}")
        reports = list(pathlib.Path(directory).glob("results/*-report-full.json"))
        if len(reports) != 1:
            raise RuntimeError(f"expected one full report, got {len(reports)}\n{result.stdout}\n{result.stderr}")
        benchmarks = json.loads(reports[0].read_text(encoding="utf-8"))["Benchmarks"]
        if "executed benchmarks: 2" not in result.stdout:
            raise RuntimeError(f"BenchmarkDotNet did not execute both benchmarks\n{result.stdout}\n{result.stderr}")
        if len(benchmarks) != 2 or {b["Method"] for b in benchmarks} != {"BaselineRun", "CurrentRun"}:
            raise RuntimeError("expected BaselineRun and CurrentRun benchmark results")
        for benchmark in benchmarks:
            statistics = benchmark.get("Statistics")
            if not statistics or len(statistics.get("OriginalValues", [])) != 20:
                raise RuntimeError(f"missing measurement samples: {benchmark['Method']}")
        print("PASS spawn benchmark: two methods, 20 samples each")


if __name__ == "__main__":
    main()
