#!/usr/bin/env python3
import argparse
import csv
import hashlib
import importlib.util
import json
from pathlib import Path


EXPECTED = {
    "generator_instances": 44,
    "operational_rows": 4356,
    "accepted_rows": 352,
    "observable_strong_rows": 256,
    "source_valid_rows": 321,
    "wrong_source_family_rows": 31,
    "out_of_language_control_accepted_rows": 0,
    "in_language_accepted_instances": (20, 24),
    "strong_in_language_instances": (16, 24),
    "lcg24_recovered_instances": (0, 4),
}


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def load_decoder(root: Path):
    decoder_path = root / "research/season-07/decoder/season7_decode.py"
    spec = importlib.util.spec_from_file_location("season7_decode", decoder_path)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"cannot load decoder: {decoder_path}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def require(condition: bool, message: str):
    if not condition:
        raise AssertionError(message)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", default=".")
    parser.add_argument("--run", default="20260711-133929-c05a0c2507")
    parser.add_argument("--correction", default="20260711-230901-scoring-correction")
    parser.add_argument("--report")
    args = parser.parse_args()

    root = Path(args.root).resolve()
    run_dir = root / "research/season-07/runs" / args.run
    bench_dir = root / "research/season-07/benchmarks" / args.run
    private_dir = root / "research/season-07/private_truth" / args.run
    corr_dir = root / "research/season-07/corrections" / args.correction

    operational_csv = run_dir / "results_operational.csv"
    corrected_csv = corr_dir / "corrected_scored_results.csv"
    public_manifest = bench_dir / "public_manifest.json"
    private_truth = private_dir / "private_truth_manifest.json"

    for path in [operational_csv, corrected_csv, public_manifest, private_truth]:
        require(path.exists(), f"missing required file: {path}")

    with operational_csv.open(newline="", encoding="utf-8-sig") as f:
        operational = list(csv.DictReader(f))
    with corrected_csv.open(newline="", encoding="utf-8-sig") as f:
        corrected = list(csv.DictReader(f))

    require(len(operational) == EXPECTED["operational_rows"], f"operational rows mismatch: {len(operational)}")
    require(len(corrected) == EXPECTED["operational_rows"], f"corrected rows mismatch: {len(corrected)}")

    instances = {r["generator_instance_id"] for r in corrected}
    require(len(instances) == EXPECTED["generator_instances"], f"generator instances mismatch: {len(instances)}")

    accepted = sum(r["accepted"] == "True" for r in corrected)
    strong = sum(r["operational_claim"] == "observable-strong" for r in operational)
    source_valid = sum(r["source_family_identification_valid"] == "True" for r in corrected)
    wrong_source = sum(r["source_identification_false_acceptance"] == "True" for r in corrected)
    out_control_accepted = sum((r["in_language"] != "True") and (r["accepted"] == "True") for r in corrected)

    require(accepted == EXPECTED["accepted_rows"], f"accepted rows mismatch: {accepted}")
    require(strong == EXPECTED["observable_strong_rows"], f"observable-strong rows mismatch: {strong}")
    require(source_valid == EXPECTED["source_valid_rows"], f"source-valid rows mismatch: {source_valid}")
    require(wrong_source == EXPECTED["wrong_source_family_rows"], f"wrong-source-family rows mismatch: {wrong_source}")
    require(out_control_accepted == EXPECTED["out_of_language_control_accepted_rows"], f"control accepted rows mismatch: {out_control_accepted}")

    in_lang_instances = {r["generator_instance_id"] for r in corrected if r["in_language"] == "True"}
    in_lang_accepted = {r["generator_instance_id"] for r in corrected if r["in_language"] == "True" and r["accepted"] == "True"}
    strong_instances = {
        corrected[i]["generator_instance_id"]
        for i, r in enumerate(operational)
        if corrected[i]["in_language"] == "True" and r["operational_claim"] == "observable-strong"
    }
    lcg24_instances = {r["generator_instance_id"] for r in corrected if r["truth_family"] == "Lcg24"}
    lcg24_recovered = {r["generator_instance_id"] for r in corrected if r["truth_family"] == "Lcg24" and r["accepted"] == "True"}

    require((len(in_lang_accepted), len(in_lang_instances)) == EXPECTED["in_language_accepted_instances"], "in-language accepted instance mismatch")
    require((len(strong_instances), len(in_lang_instances)) == EXPECTED["strong_in_language_instances"], "strong in-language instance mismatch")
    require((len(lcg24_recovered), len(lcg24_instances)) == EXPECTED["lcg24_recovered_instances"], "LCG24 recovery mismatch")

    public = json.loads(public_manifest.read_text(encoding="utf-8-sig"))
    require(len(public["sequences"]) == EXPECTED["generator_instances"], f"public input count mismatch: {len(public['sequences'])}")
    targets = {}
    for seq in public["sequences"]:
        target_path = bench_dir / seq["PublicPath"]
        require(target_path.exists(), f"missing public input: {target_path}")
        actual = sha256_file(target_path)
        require(actual.lower() == seq["Sha256"].lower(), f"public input SHA mismatch: {seq['SequenceId']}")
        targets[seq["SequenceId"]] = target_path

    decoder = load_decoder(root)
    decode_ok = 0
    sha_ok = 0
    byte_ok = 0
    for row in operational:
        bitstream = run_dir / row["bitstream_file"]
        require(bitstream.exists(), f"missing bitstream: {bitstream}")
        decoded, checksum_ok = decoder.decode(str(bitstream))
        decode_ok += 1
        if checksum_ok:
            sha_ok += 1
        target = targets[row["sequence_id"]].read_bytes()
        if decoded == target:
            byte_ok += 1

    require(decode_ok == EXPECTED["operational_rows"], f"decoded row mismatch: {decode_ok}")
    require(sha_ok == EXPECTED["operational_rows"], f"decoder SHA mismatch: {sha_ok}")
    require(byte_ok == EXPECTED["operational_rows"], f"decoder target-byte mismatch: {byte_ok}")

    result = {
        "status": "ok",
        "run": args.run,
        "correction": args.correction,
        "operational_rows": len(operational),
        "generator_instances": len(instances),
        "accepted_rows": accepted,
        "observable_strong_rows": strong,
        "source_valid_rows": source_valid,
        "wrong_source_family_rows": wrong_source,
        "out_of_language_control_accepted_rows": out_control_accepted,
        "in_language_accepted_instances": f"{len(in_lang_accepted)}/{len(in_lang_instances)}",
        "strong_in_language_instances": f"{len(strong_instances)}/{len(in_lang_instances)}",
        "lcg24_recovered_instances": f"{len(lcg24_recovered)}/{len(lcg24_instances)}",
        "decoder_decode_success": decode_ok,
        "decoder_sha256_success": sha_ok,
        "decoder_target_byte_match": byte_ok,
        "public_inputs": len(public["sequences"]),
    }

    if args.report:
        Path(args.report).write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(result, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
