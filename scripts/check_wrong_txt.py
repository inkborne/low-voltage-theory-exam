#!/usr/bin/env python3
"""Match a simplified wrong-question text file against src/bank.json."""

import argparse
import json
import re
import sys
import unicodedata
from difflib import SequenceMatcher
from pathlib import Path


OCR_REPLACEMENTS = {
    "川类": "Ⅲ类",
    "三类": "Ⅲ类",
    "Ⅱ类": "Ⅱ类",
    "I类": "Ⅰ类",
}


def normalize(text):
    value = unicodedata.normalize("NFKC", text or "").lower()
    for old, new in OCR_REPLACEMENTS.items():
        value = value.replace(old.lower(), new.lower())
    value = re.sub(r"[\s，。；：、,.!?！？（）()\[\]【】《》<>“”\"'‘’—…·:：/\\_\-+=%]+", "", value)
    return value


def bigrams(value):
    if len(value) < 2:
        return {value}
    return {value[i : i + 2] for i in range(len(value) - 1)}


def similarity(left, right):
    a, b = normalize(left), normalize(right)
    if not a or not b:
        return 0.0
    if a == b:
        return 1.0
    ratio = SequenceMatcher(None, a, b).ratio()
    ga, gb = bigrams(a), bigrams(b)
    jaccard = len(ga & gb) / max(1, len(ga | gb))
    return ratio * 0.65 + jaccard * 0.35


def parse_txt(path):
    lines = path.read_text(encoding="utf-8-sig").splitlines()
    entries = []
    for index, line in enumerate(lines):
        match = re.match(r"^(\d+)\.\s*(.+)$", line)
        if not match or index + 1 >= len(lines):
            continue
        answer_line = lines[index + 1]
        answer_match = re.match(r"^答案：(.+)$", answer_line)
        if not answer_match:
            continue
        entries.append(
            {
                "number": int(match.group(1)),
                "question": match.group(2).strip(),
                "answer": answer_match.group(1).strip(),
            }
        )
    return entries


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")

    parser = argparse.ArgumentParser()
    parser.add_argument("txt", type=Path)
    parser.add_argument("--bank", type=Path, default=Path("src/bank.json"))
    parser.add_argument("--threshold", type=float, default=0.72)
    args = parser.parse_args()

    bank = json.loads(args.bank.read_text(encoding="utf-8"))
    entries = parse_txt(args.txt)
    results = []
    issues = []

    for entry in entries:
        answer = entry["answer"]
        if answer in ("正确", "错误"):
            kind = "judge"
            candidates = bank["judges"]
        elif re.match(r"^[ABCD]\.", answer):
            kind = "single"
            candidates = bank["singles"]
        else:
            issues.append({**entry, "issue": "无法识别答案格式"})
            continue

        scored = sorted(
            (
                (similarity(entry["question"], candidate["q"]), index, candidate)
                for index, candidate in enumerate(candidates)
            ),
            key=lambda item: item[0],
            reverse=True,
        )
        score, source_index, candidate = scored[0]
        margin = score - (scored[1][0] if len(scored) > 1 else 0.0)
        if kind == "judge":
            expected = "正确" if candidate["a"] == 1 else "错误"
            answer_ok = normalize(answer) == normalize(expected)
        else:
            letter = answer[0].upper()
            expected_index = int(candidate["a"])
            expected_letter = chr(65 + expected_index)
            answer_ok = letter == expected_letter
            option_text = answer.split(".", 1)[1].strip() if "." in answer else ""
            if answer_ok and option_text:
                answer_ok = similarity(option_text, candidate["o"][expected_index]) >= 0.55
            expected = f"{expected_letter}. {candidate['o'][expected_index]}"

        result = {
            **entry,
            "kind": kind,
            "sourceIndex": source_index,
            "sourceQuestion": candidate["q"],
            "expectedAnswer": expected,
            "score": round(score, 4),
            "margin": round(margin, 4),
            "answerOk": answer_ok,
        }
        results.append(result)
        if score < args.threshold:
            issues.append({**result, "issue": "题干匹配置信度低"})
        elif margin < 0.025:
            issues.append({**result, "issue": "存在相近候选题，需人工复核"})
        elif not answer_ok:
            issues.append({**result, "issue": "答案与题库不一致"})

    answer_errors = [item for item in results if not item["answerOk"]]
    low_confidence = [item for item in results if item["score"] < args.threshold]

    print(f"entries={len(entries)} matched={len(results)}")
    print(f"answer_errors={len(answer_errors)} low_confidence={len(low_confidence)}")
    for item in answer_errors:
        print(
            f"ANSWER #{item['number']} [{item['kind']}] "
            f"txt={item['answer']} expected={item['expectedAnswer']} "
            f"score={item['score']:.3f} bankIndex={item['sourceIndex']} "
            f"question={item['question']}"
        )
    for item in low_confidence:
        print(
            f"LOW #{item['number']} score={item['score']:.3f} "
            f"txt={item['question']} | nearest={item['sourceQuestion']}"
        )
    print("MATCH_REPORT_JSON=" + json.dumps(results, ensure_ascii=False))


if __name__ == "__main__":
    main()
