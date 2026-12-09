#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""题库解析工程工具：分片 / 合并 / 校验。

用法：
  python scripts/explanations.py split
  python scripts/explanations.py merge
  python scripts/explanations.py validate
  python scripts/explanations.py verify      # 校验合并结果与分片一致
  python scripts/explanations.py sample 20  # 随机抽检 20 题
"""
import io
import json
import os
import random
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BANK = os.path.join(ROOT, "src", "bank.json")
TARGET = os.path.join(ROOT, "src", "explanations.json")
TASKS = os.path.join(ROOT, "data", "explain", "tasks")
OUT = os.path.join(ROOT, "data", "explain", "out")

PARTS_SINGLE = 4
PARTS_JUDGE = 6


def load(path):
    with io.open(path, encoding="utf-8") as f:
        return json.load(f)


def save(path, data):
    with io.open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=1)
        f.write("\n")


def chunks(items, count):
    size = (len(items) + count - 1) // count
    return [list(range(k * size, min(len(items), (k + 1) * size)))
            for k in range(count)]


def split():
    bank = load(BANK)
    for d in (TASKS, OUT):
        if not os.path.isdir(d):
            os.makedirs(d)
    singles, judges = bank["singles"], bank["judges"]
    for n, idxs in enumerate(chunks(singles, PARTS_SINGLE), 1):
        save(os.path.join(TASKS, "s%02d.json" % n), {
            "part": "s%02d" % n,
            "kind": "single",
            "items": [dict(i=i, **singles[i]) for i in idxs],
        })
    for n, idxs in enumerate(chunks(judges, PARTS_JUDGE), 1):
        save(os.path.join(TASKS, "j%02d.json" % n), {
            "part": "j%02d" % n,
            "kind": "judge",
            "items": [dict(i=i, **judges[i]) for i in idxs],
        })
    print("split: %d single tasks, %d judge tasks -> %s" %
          (PARTS_SINGLE, PARTS_JUDGE, TASKS))


def merge():
    bank = load(BANK)
    s = [None] * len(bank["singles"])
    j = [None] * len(bank["judges"])
    for name in sorted(os.listdir(OUT)):
        if not name.endswith(".json"):
            continue
        doc = load(os.path.join(OUT, name))
        for item in doc.get("singles", []):
            s[item["i"]] = {"p": item["p"], "opts": item["opts"]}
        for item in doc.get("judges", []):
            j[item["i"]] = {
                "p": item["p"], "why": item["why"], "fix": item.get("fix", ""),
            }
    overridesPath = os.path.join(os.path.dirname(OUT), "overrides.json")
    applied = 0
    if os.path.exists(overridesPath):
        reviewed = load(overridesPath)
        for key, value in reviewed.get("singles", {}).items():
            index = int(key)
            if 0 <= index < len(s):
                s[index] = {"p": value["p"], "opts": value["opts"]}
                applied += 1
        for key, value in reviewed.get("judges", {}).items():
            index = int(key)
            if 0 <= index < len(j):
                j[index] = {
                    "p": value["p"], "why": value["why"],
                    "fix": value.get("fix", ""),
                }
                applied += 1

    missing_s = [i for i, v in enumerate(s) if v is None]
    missing_j = [i for i, v in enumerate(j) if v is None]
    if missing_s or missing_j:
        print("MERGE INCOMPLETE: singles=%d judges=%d" %
              (len(missing_s), len(missing_j)))
        print("  singles missing:", missing_s[:30])
        print("  judges missing :", missing_j[:30])
        return False
    save(TARGET, {
        "version": 2,
        "note": "解析依据低压电工作业安全技术培训考核通用教材与现行国家标准通用表述编写；"
                "题库中少数答案与通用教材口径存在分歧或数值疑似录入误差的条目已在解析中如实标注。"
                "解析仅用于练习自测，具体数值与考核口径以当地现行标准和指定题库为准。",
        "singles": s,
        "judges": j,
    })
    print("merged -> %s (%d singles, %d judges, %d reviewed overrides)" %
          (TARGET, len(s), len(j), applied))
    return True


# 只匹配明确的占位内容；「忽略」「略低」「无法确定」等是正常中文表达，不能按子串判废。
BAD_SUBSTRINGS = ["TODO", "FIXME", "待补充", "待完善", "XXX", "placeholder", "（略）"]
BAD_EXACT = {"略", "同上", "同前", "不知道", "无", "-", "--", "...", "…", "待定", "TBD"}


def is_placeholder(text):
    stripped = (text or "").strip()
    return stripped in BAD_EXACT or any(b in stripped for b in BAD_SUBSTRINGS)


def validate():
    if not os.path.exists(TARGET):
        print("missing", TARGET)
        return False
    bank, exp = load(BANK), load(TARGET)
    errors = []
    if len(exp.get("singles", [])) != len(bank["singles"]):
        errors.append("singles count %d != %d" %
                      (len(exp.get("singles", [])), len(bank["singles"])))
    if len(exp.get("judges", [])) != len(bank["judges"]):
        errors.append("judges count %d != %d" %
                      (len(exp.get("judges", [])), len(bank["judges"])))
    for i, (q, e) in enumerate(zip(bank["singles"], exp.get("singles", []))):
        if not isinstance(e.get("p"), str) or not e["p"].strip():
            errors.append("s%d: empty point" % i)
        opts = e.get("opts")
        if not isinstance(opts, list) or len(opts) != len(q["o"]):
            errors.append("s%d: opts length %s != %d" %
                          (i, len(opts) if isinstance(opts, list) else "?", len(q["o"])))
            continue
        for k, text in enumerate(opts):
            if not isinstance(text, str) or len(text.strip()) < 8:
                errors.append("s%d.opt%d: too short" % (i, k))
            if is_placeholder(text):
                errors.append("s%d.opt%d: placeholder" % (i, k))
        right = opts[q["a"]] if isinstance(opts, list) and q["a"] < len(opts) else ""
        if "正确" not in right and "应选" not in right and "答案" not in right:
            errors.append("s%d: correct option not marked" % i)
        for k, text in enumerate(opts):
            if k != q["a"] and ("错误" not in text and "不对" not in text
                                and "并非" not in text and "不适用" not in text
                                and "不是" not in text and "错在" not in text):
                errors.append("s%d.opt%d: wrong option not explained as wrong" % (i, k))
    for i, (q, e) in enumerate(zip(bank["judges"], exp.get("judges", []))):
        if not isinstance(e.get("p"), str) or not e["p"].strip():
            errors.append("j%d: empty point" % i)
        why = e.get("why", "")
        if not isinstance(why, str) or len(why.strip()) < 8:
            errors.append("j%d: why too short" % i)
        if is_placeholder(why):
            errors.append("j%d: placeholder in why" % i)
        if q["a"] == 0:
            fix = e.get("fix", "")
            if not isinstance(fix, str) or len(fix.strip()) < 6:
                errors.append("j%d: false statement needs fix" % i)
        marker = "正确" if q["a"] == 1 else "错误"
        if marker not in why:
            errors.append("j%d: why missing verdict word '%s'" % (i, marker))
    print("validate: %d errors" % len(errors))
    for line in errors[:60]:
        print("  ", line)
    if len(errors) > 60:
        print("   ... %d more" % (len(errors) - 60))
    return not errors


def verify():
    """确认 src/explanations.json 与分片 + 人工复核修订完全一致。"""
    if not os.path.exists(TARGET):
        print("verify: missing", TARGET)
        return False
    before = load(TARGET)
    if not merge():
        return False
    after = load(TARGET)
    if before == after:
        print("verify: explanations.json is up to date")
        return True
    save(TARGET, before)
    print("verify: OUT OF DATE — 请运行 python scripts/explanations.py merge")
    return False


def sample(count):
    bank, exp = load(BANK), load(TARGET)
    idx = random.sample(range(len(bank["singles"]) + len(bank["judges"])), count)
    ns = len(bank["singles"])
    for i in sorted(idx):
        if i < ns:
            q, e = bank["singles"][i], exp["singles"][i]
            print("[单选 %d] %s (答案 %s)" % (i, q["q"], "ABCD"[q["a"]]))
            print("  知识点:", e["p"])
            for k, o in enumerate(q["o"]):
                print("  %s %s => %s" % ("*" if k == q["a"] else " ", o, e["opts"][k]))
        else:
            k = i - ns
            q, e = bank["judges"][k], exp["judges"][k]
            print("[判断 %d] %s (答案 %s)" % (k, q["q"], "正确" if q["a"] else "错误"))
            print("  知识点:", e["p"])
            print("  依据:", e["why"])
            if q["a"] == 0:
                print("  改正:", e["fix"])
        print()


if __name__ == "__main__":
    cmd = sys.argv[1] if len(sys.argv) > 1 else "validate"
    if cmd == "split":
        split()
    elif cmd == "merge":
        sys.exit(0 if merge() else 1)
    elif cmd == "verify":
        sys.exit(0 if verify() else 1)
    elif cmd == "sample":
        sample(int(sys.argv[2]) if len(sys.argv) > 2 else 10)
    else:
        sys.exit(0 if validate() else 1)
