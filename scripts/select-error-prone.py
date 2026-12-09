#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""易错题专项题库筛选器。

    从 src/bank.json 的 1218 道原始题中，按可解释的「易错度」评分认真筛出 500 道，
并把 src/explanations.json 里已经逐题复核过的解析原样带入，生成自包含的
src/error-prone.json。题目、答案、解析都不重新编写，正确性由既有复核结果保证。

用法：
  python scripts/select-error-prone.py            # 生成题库 + 筛选报告
  python scripts/select-error-prone.py --check   # 只校验现有产物与筛选规则一致
"""
import io
import json
import os
import re
import sys
from collections import Counter, defaultdict

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BANK = os.path.join(ROOT, "src", "bank.json")
EXPLANATIONS = os.path.join(ROOT, "src", "explanations.json")
OVERRIDES = os.path.join(ROOT, "data", "explain", "overrides.json")
TARGET = os.path.join(ROOT, "src", "error-prone.json")
REPORT = os.path.join(ROOT, "data", "error-prone", "selection-report.json")

TOTAL = 500
QUOTA_JUDGE = 290           # 与题库 706:512 的题型比例一致
QUOTA_SINGLE = TOTAL - QUOTA_JUDGE
# 低于该分的题没有任何实质易错特征（多为纯概念填空），不进入专项库。
MIN_SCORE = 3
MIN_PER_TOPIC = {"judge": 8, "single": 6}
MAX_PER_TOPIC = {"judge": 52, "single": 42}

# 知识点按「具体 -> 通用」排序，第一个命中的作为主知识点，其余记为标签。
# 顺序刻意把设备/装置类放在通用安全类之前，避免「钳」「触电」这类泛词抢走分类。
TOPICS = [
    ("漏电保护与剩余电流动作保护", r"漏电|剩余电流|RCD|漏电保护|漏电断路器|动作电流|漏电动作|漏电开关"),
    ("变压器与电容器", r"变压器|电容器|电容补偿|无功补偿|放电装置|变压器油|调压|并联电容|电容组"),
    ("触电防护与急救", r"触电事故|触电者|触电急救|人体触电|电击|电伤|心肺复苏|人工呼吸|胸外|脱离电源|安全电压|特低电压|ELV|摆脱电流|致命|急救|心室|人体电阻"),
    ("接地接零与保护导体", r"接地|接零|重复接地|工作接地|PE线|PEN|等电位|保护线|接地电阻|接地体|跨步电压|接触电压|TN-|TT系统|IT系统|中性点|零线"),
    ("电气防火防爆", r"火灾|灭火|爆炸|易燃易爆|防火|消防|燃烧|干粉|二氧化碳灭火器|泡沫|砂土"),
    ("安全法规与作业管理", r"安全生产法|特种作业|操作证|刑法|条例|规定|规程|标准|工作票|工作许可|监护|培训|考核|事故|法律责任|生产经营单位|从业人员|隐患|应急预案|GB/T|GB |标志牌|安全标志|禁止合闸|止步"),
    ("高处作业与安全用具", r"登杆|高处|安全带|保险绳|脚扣|登高板|梯子|验电|验电器|绝缘手套|绝缘靴|绝缘棒|标示牌|遮栏|安全用具|挂牌|安全帽|尖嘴钳|钢丝钳|剥线钳|电工刀|螺丝刀|扳手|锡焊|手持电动工具"),
    ("绝缘屏护间距与防雷", r"绝缘|屏护|间距|兆欧表|绝缘电阻|避雷|防雷|雷电|过电压|静电|电气间隙|爬电|安全距离"),
    ("电动机与拖动", r"电动机|电机|绕组|定子|转子|转差|起动|启动|制动|反转|异步|铭牌|额定转速|转矩|星三角|Y-△|降压起动|短时定额"),
    ("电工仪表与测量", r"万用表|钳形电流表|钳形表|电流表|电压表|功率表|电能表|电度表|兆欧表|互感器|电流互感|电压互感|仪表|摇表|量程|读数|测量"),
    ("低压电器与开关设备", r"刀开关|隔离开关|负荷开关|熔断器|断路器|接触器|继电器|热继电器|按钮|组合开关|低压电器|灭弧|触头|熔体|熔断|磁力起动器|行程开关|万能转换|空气开关|脱扣|整定|开关|插座|插头|配电电器"),
    ("照明与配电线路", r"照明|灯具|灯泡|灯管|导线|电缆|截面|敷设|配线|布线|线路|穿管|铝绞线|钢芯|卤钨|白炽|荧光|镇流器|开关箱|配电箱|配电装置|电光源|灯座|螺口"),
    ("电工基础与电路", r"欧姆定律|电阻|电流|电压|功率|感抗|容抗|电感|电容|电抗|串联|并联|交流电路|正弦|频率|相位|有功|无功|功率因数|焦耳|磁场|磁力线|感应电动势|电动势|基尔霍夫|三相|电场|电位|导体|半导体|带电|电子|楞次"),
]
FALLBACK_TOPIC = "综合概念与电气标识"
TOPIC_PATTERNS = [(name, re.compile(pattern)) for name, pattern in TOPICS]

# 数值参数题：题干里的具体量值，或选项本身就是一组数值。
NUMERIC_TEXT = re.compile(
    r"\d+(?:\.\d+)?\s*(?:kV·A|V·A|r/min|kV|mV|kA|mA|kΩ|MΩ|kW|mm|cm|"
    r"Hz|min|V|A|W|Ω|s|m|℃|%|倍|度|年|次|极|小时|分钟|秒|r\b)")
NUMERIC_OPTION = re.compile(r"\d")
NEGATION = re.compile(r"不得|不能|不可|不可以|不允许|不应|禁止|严禁|无需|无须|不必|不用|不准|不属于|不包括|错误|不能采用|不宜|不可选用|不是|无需|未|没有|无需")
ABSOLUTE = re.compile(r"所有|任何|一律|必须|均应|均须|都可以|完全|只能|一定|全部|无论如何|无论|始终|绝不|凡是|凡在|都应当|均可")
COUNTERINTUITIVE = re.compile(
    r"带电作业|带电灭火|用手触摸|湿手|铜丝|铁丝代替|铝线代替|短接|越级|"
    r"先合闸|直接用手|带负荷|用水灭|泡沫灭火|不必停电|无需停电|拆除接地|"
    r"代替熔体|用铜丝|用铁丝|带负荷拉闸|带负荷合闸")
LAW = re.compile(r"《|GB/T|GB\d|规程|标准|条例|安全生产法|刑法|管理规定|司法解释|责任|处罚|有期徒刑")
# 反向选择题：要求选出「错误 / 不属于 / 不能用」的那一项，习惯性选正确项就会做错。
REVERSE_SELECTION = re.compile(
    r"不属于|不包括|错误的是|不正确的|不能作为|不可选用|不能用于|不能采用|"
    r"不宜|不应选用|不适用的|不属于|不包括|不可选|不能作为|不属于")
DEFINITION = re.compile(r"（\s*）\s*(?:是|指|为|属于|称为|表示|定义为)|称为|是指|指的是|定义为|叫做")
OPTION_NEGATION = re.compile(r"不|无|非|未|没有|禁止|严禁")
# 复核解析里出现这些字样，说明该题本身存在教材口径分歧或数值存疑。
DISPUTED = re.compile(r"口径|分歧|录入误差|录入放大|不要记反|不要据此|不要误以为|复习时|需注意")

# 同一组里命中两个及以上词，说明题目在考查易混概念，最容易对调选错。
CONFUSABLE_GROUPS = [
    ("接地方式", ["保护接地", "保护接零", "工作接地", "重复接地", "接地", "接零", "中性点", "零线"]),
    ("功率概念", ["有功", "无功", "视在", "功率因数"]),
    ("交流参数", ["感抗", "容抗", "阻抗", "电抗", "相位", "相位差"]),
    ("开关电器", ["熔断器", "断路器", "隔离开关", "负荷开关", "刀开关", "接触器", "继电器"]),
    ("保护功能", ["短路保护", "过载保护", "欠压", "失压", "漏电保护", "过流"]),
    ("接线方式", ["串联", "并联", "星形", "三角形", "Y形", "△形", "混联"]),
    ("电压概念", ["安全电压", "特低电压", "额定电压", "工作电压", "对地电压"]),
    ("安全技术措施", ["验电", "放电", "挂接地线", "停电", "送电", "装设遮栏", "悬挂标示牌"]),
    ("绝缘防护", ["绝缘", "屏护", "间距", "安全距离"]),
    ("触电电压", ["接触电压", "跨步电压"]),
    ("低压系统", ["TN", "TT", "IT", "PE", "PEN"]),
    ("电流电压种类", ["交流", "直流", "工频", "高频", "正弦"]),
]


def load(path):
    with io.open(path, encoding="utf-8") as handle:
        return json.load(handle)


def save(path, data):
    directory = os.path.dirname(path)
    if directory and not os.path.isdir(directory):
        os.makedirs(directory)
    with io.open(path, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(data, handle, ensure_ascii=False, indent=1)
        handle.write("\n")


def classify(text):
    """返回 (主知识点, 全部命中知识点)。"""
    hits = [name for name, pattern in TOPIC_PATTERNS if pattern.search(text)]
    return (hits[0] if hits else FALLBACK_TOPIC), hits


def confusable_hits(text):
    result = []
    for label, words in CONFUSABLE_GROUPS:
        found = [word for word in words if word in text]
        if len(found) >= 2:
            result.append((label, found))
    return result


def numeric_fragments(text, limit=3):
    return [m.group(0).strip() for m in NUMERIC_TEXT.finditer(text)][:limit]


def question_hint(text, limit=60):
    """给易错原因附上题目本身的辨识点，避免大量同质模板句。"""
    compact = re.sub(r"\s+", "", text or "")
    return compact[:limit] + ("…" if len(compact) > limit else "")


def lookalike_options(options):
    """选项之间文字高度相近（形近干扰项），是单选题最典型的失分点。"""
    if len(options) < 2:
        return False
    sets = [trigrams(option or "") for option in options]
    pairs = 0
    for i in range(len(sets)):
        for j in range(i + 1, len(sets)):
            union = len(sets[i] | sets[j])
            if union and len(sets[i] & sets[j]) / float(union) >= 0.40:
                pairs += 1
    return pairs >= 2 or (len(options) == 2 and pairs >= 1)


def score_question(kind, question, source_answer, explanation_note, disputed):
    """按易错特征打分，并返回 (分数, 命中特征, 易错原因)。

    易错原因按信息量排序后取前三条，保证每题的说明都是具体、可核对的，
    不落回「本题容易错」这类空话。
    """
    text = question["q"]
    options = question.get("o") or []
    option_text = " ".join(option or "" for option in options)
    score = 0
    features = []
    reasons = []          # (权重, 说明)

    fragments = numeric_fragments(text)
    numeric_options = sum(1 for option in options if NUMERIC_OPTION.search(option or ""))
    if fragments or numeric_options >= 2:
        score += 4
        features.append("数值参数")
        detail = "、".join(fragments) if fragments else "选项为一组数值"
        reasons.append((8, "需要记住具体参数（" + detail + "），数值类最易记混"))

    if disputed:
        score += 12
        features.append("口径分歧(人工复核)")
        reasons.append((12, "答案与通用教材口径存在分歧或数值存疑，务必读解析里的辨析"))

    if kind == "single" and REVERSE_SELECTION.search(text):
        score += 3
        features.append("反向选择")
        reasons.append((10, "要求选出「错误 / 不属于 / 不可用」的一项，按惯性挑正确项就会做反"))

    if kind == "judge" and source_answer == 0:
        score += 3
        features.append("错误陈述判断")
        reasons.append((9, "题干本身是错误陈述，容易凭印象判为「正确」"))

    neg = [m.group(0) for m in NEGATION.finditer(text)]
    if neg:
        score += 3
        features.append("否定/禁止表述")
        words = "、".join(dict.fromkeys(neg))[:24]
        reasons.append((7, "含否定或禁止表述「" + words + "」，容易把「应做」看成「不该做」"))

    confusables = confusable_hits(text)
    if confusables:
        score += 3
        features.append("易混概念")
        label, words = confusables[0]
        reasons.append((8, "考查易混概念「" + "／".join(words[:3]) + "」，概念对调即错"))

    option_confusables = confusable_hits(option_text)
    if option_confusables:
        score += 2
        features.append("选项概念辨析")
        label, words = option_confusables[0]
        reasons.append((7, "选项是一组相近术语（" + "／".join(words[:3]) + "），需逐项辨析才能排除干扰项"))

    if kind == "single" and lookalike_options(options):
        score += 2
        features.append("形近干扰项")
        reasons.append((9, "选项文字高度相近（" +
                        "／".join((option or "")[:9] for option in options[:3]) +
                        "），一字之差最容易看错组合"))

    risky = [m.group(0) for m in COUNTERINTUITIVE.finditer(text)]
    if risky:
        score += 3
        features.append("反直觉/高危操作")
        reasons.append((9, "涉及「" + "、".join(dict.fromkeys(risky))[:20] +
                        "」等高危或反直觉做法，凭经验直觉容易选反"))

    absolute = [m.group(0) for m in ABSOLUTE.finditer(text)]
    if absolute:
        score += 2
        features.append("绝对化措辞")
        reasons.append((6, "含「" + "、".join(dict.fromkeys(absolute))[:20] +
                        "」等绝对化措辞，判断题里最容易被反例推翻"))

    law = [m.group(0) for m in LAW.finditer(text)]
    if law:
        score += 2
        features.append("法规/标准条文")
        reasons.append((5, "涉及「" + "、".join(dict.fromkeys(law))[:20] +
                        "」等法规或标准表述，条件与措辞需逐字比对"))

    length = len(text)
    if length >= 60:
        score += 2
        features.append("长题干")
        if length >= 100:
            score += 1
            reasons.append((6, "长题干（" + str(length) + " 字）含多重条件，容易漏读限定"))
        else:
            reasons.append((4, "题干较长，限定条件多，容易漏读"))

    disputed_marks = [m.group(0) for m in DISPUTED.finditer(explanation_note)]
    if disputed_marks:
        score += 2
        features.append("解析含辨析提示")
        reasons.append((8, "解析里特意补了「" + "、".join(dict.fromkeys(disputed_marks))[:20] +
                        "」之类的辨析说明，属于公认的理解陷阱"))

    if kind == "single":
        if source_answer > 0:
            score += 1
            features.append("非首项答案")
        if len(options) == 4:
            score += 1
            features.append("四选一")
        if any(OPTION_NEGATION.search(option or "") for option in options):
            score += 1
            features.append("选项含否定词")
            reasons.append((4, "干扰项里带否定词，容易看漏「不／无／未」而改变判断"))
        if DEFINITION.search(text):
            score += 1
            features.append("概念定义题")
            reasons.append((5, "概念定义型题目，注意与相邻术语区分，别按字面想当然"))

    reasons.sort(key=lambda pair: -pair[0])
    trap = "；".join(text for _, text in reasons[:3]) + "。" if reasons else \
        "围绕「" + classify(text)[0] + "」设问，需结合解析逐项核对。"
    hint = question_hint(text)
    if hint:
        trap += "题目辨识点：「" + hint + "」。"
    return score, features, trap


def trigrams(text):
    compact = re.sub(r"[\s，。、（）()：:；;\"'“”‘’]", "", text)
    return set(compact[i:i + 3] for i in range(max(0, len(compact) - 2)))


def too_similar(text, accepted_grams):
    """抑制同一考点的近似重复题，保证 500 题覆盖面。"""
    grams = trigrams(text)
    if not grams:
        return False
    for other in accepted_grams:
        union = len(grams | other)
        if union and len(grams & other) / float(union) > 0.72:
            return True
    return False


def build():
    bank = load(BANK)
    explanations = load(EXPLANATIONS)
    overrides = load(OVERRIDES)
    forced = set()
    for key in overrides.get("singles", {}):
        forced.add(("single", int(key)))
    for key in overrides.get("judges", {}):
        forced.add(("judge", int(key)))

    pool = {"single": [], "judge": []}
    for kind, source, exp in (
        ("single", bank["singles"], explanations["singles"]),
        ("judge", bank["judges"], explanations["judges"]),
    ):
        for index, question in enumerate(source):
            note = ""
            if kind == "single":
                note = " ".join(exp[index].get("opts") or [])
            else:
                note = (exp[index].get("why") or "") + (exp[index].get("fix") or "")
            score, features, trap = score_question(
                kind, question, question["a"], note, (kind, index) in forced)
            topic, tags = classify(question["q"])
            pool[kind].append({
                "kind": kind,
                "index": index,
                "question": question,
                "explanation": exp[index],
                "score": score,
                "features": features,
                "trap": trap,
                "topic": topic,
                "tags": tags,
                "forced": (kind, index) in forced,
            })

    selected = []
    for kind, quota in (("judge", QUOTA_JUDGE), ("single", QUOTA_SINGLE)):
        all_of_kind = pool[kind]
        # 先剔除没有任何易错特征的题，再在合格候选里做知识点配额。
        candidates = [x for x in all_of_kind if x["score"] >= MIN_SCORE]
        if len(candidates) < quota:
            raise SystemExit("%s 合格候选不足：%d < %d" %
                             (kind, len(candidates), quota))
        by_topic = defaultdict(list)
        for item in candidates:
            by_topic[item["topic"]].append(item)
        for group in by_topic.values():
            group.sort(key=lambda x: (-x["score"], x["index"]))

        chosen = set()
        counts = Counter()
        accepted_grams = []

        def take(item):
            chosen.add(item["index"])
            counts[item["topic"]] += 1
            accepted_grams.append(trigrams(item["question"]["q"]))

        # 1) 人工复核的口径分歧题必选：这是最容易把人带偏的一类。
        for item in sorted((x for x in candidates if x["forced"]),
                           key=lambda x: (-x["score"], x["index"])):
            take(item)
        # 2) 每个知识点保底，避免高分题全挤在「电工基础」等大类。
        for topic in sorted(by_topic, key=lambda t: (-by_topic[t][0]["score"], t)):
            need = MIN_PER_TOPIC[kind] - counts[topic]
            for item in by_topic[topic]:
                if need <= 0:
                    break
                if item["index"] in chosen:
                    continue
                if too_similar(item["question"]["q"], accepted_grams):
                    continue
                take(item)
                need -= 1
        # 3) 剩余名额按易错分从高到低补，单知识点设上限保证广度。
        ranked = sorted(candidates, key=lambda x: (-x["score"], x["index"]))
        for cap in (MAX_PER_TOPIC[kind], None):
            for item in ranked:
                if len(chosen) >= quota:
                    break
                if item["index"] in chosen:
                    continue
                if cap is not None and counts[item["topic"]] >= cap:
                    continue
                if too_similar(item["question"]["q"], accepted_grams):
                    continue
                take(item)
            if len(chosen) >= quota:
                break
        if len(chosen) < quota:
            # 相似度抑制过严时放开，宁可收录近似题也必须凑满 500。
            for item in ranked:
                if len(chosen) >= quota:
                    break
                if item["index"] not in chosen:
                    take(item)
        if len(chosen) < quota:
            # 极端情况下连合格候选都被抑制完，按易错分从全题库兜底补齐。
            for item in sorted(all_of_kind, key=lambda x: (-x["score"], x["index"])):
                if len(chosen) >= quota:
                    break
                if item["index"] not in chosen:
                    take(item)
        selected.extend(x for x in all_of_kind if x["index"] in chosen)

    if len(selected) != TOTAL:
        raise SystemExit("筛选题数异常：%d" % len(selected))

    selected.sort(key=lambda x: (-x["score"], x["kind"], x["index"]))
    for rank, item in enumerate(selected):
        item["rank"] = rank + 1
        item["level"] = 3 if rank < 100 else (2 if rank < 300 else 1)

    questions = []
    for item in selected:
        kind, index = item["kind"], item["index"]
        question, explanation = item["question"], item["explanation"]
        if kind == "judge":
            # bank 里 1=正确 / 0=错误；Item 的选项顺序是「正确、错误」，需要反转。
            answer = 0 if question["a"] == 1 else 1
            options = ["正确", "错误"]
            entry = {"why": explanation.get("why", ""), "fix": explanation.get("fix", "")}
        else:
            answer = question["a"]
            options = list(question["o"])
            entry = {"opts": list(explanation.get("opts") or [])}
        record = {
            "id": ("J" if kind == "judge" else "S") + "%04d" % index,
            "kind": kind,
            "sourceIndex": index,
            "rank": item["rank"],
            "level": item["level"],
            "score": item["score"],
            "topic": item["topic"],
            "tags": item["tags"] or [FALLBACK_TOPIC],
            "features": item["features"],
            "trap": item["trap"],
            "q": question["q"],
            "o": options,
            "a": answer,
            "sourceAnswer": question["a"],
            "p": explanation.get("p", ""),
        }
        record.update(entry)
        questions.append(record)

    document = {
        "version": 1,
        "count": TOTAL,
        "note": "本专项题库从 src/bank.json 的 1218 道原题中按易错度评分精选 500 道，"
                "题目、答案与解析均原样沿用已逐题复核的 src/explanations.json，不另行编写；"
                "a 为界面选项语义（判断题 0=正确、1=错误），sourceAnswer 为原题库取值。"
                "筛选口径见 docs/error-prone-selection.zh-CN.md。",
        "minScore": MIN_SCORE,
        "criteria": [
            "数值参数 / 选项为数值", "否定与禁止表述", "反向选择题", "易混概念对举",
            "选项概念辨析 / 形近干扰项", "绝对化措辞", "反直觉或高危操作", "法规标准长条文",
            "长题干多重条件", "错误陈述判断题", "人工复核的口径分歧题",
            "解析中的辨析提示", "概念定义题",
        ],
        "questions": questions,
    }
    return document


def validate(document):
    """独立校验产物：题数、题型配额、答案索引、解析完整性与来源一致性。"""
    bank = load(BANK)
    explanations = load(EXPLANATIONS)
    errors = []
    questions = document.get("questions", [])
    if document.get("count") != TOTAL or len(questions) != TOTAL:
        errors.append("题数不是 500")
    if len(set(q["id"] for q in questions)) != len(questions):
        errors.append("存在重复 id")
    if len(set(q["q"] for q in questions)) != len(questions):
        errors.append("存在重复题干")
    by_kind = Counter(q["kind"] for q in questions)
    if by_kind.get("judge") != QUOTA_JUDGE or by_kind.get("single") != QUOTA_SINGLE:
        errors.append("题型配额不符：%s" % dict(by_kind))
    below = [q["id"] for q in questions if q["score"] < MIN_SCORE]
    if below:
        errors.append("存在低于最低易错分的题：%s" % below[:10])
    for q in questions:
        kind, index = q["kind"], q["sourceIndex"]
        source = bank["judges"][index] if kind == "judge" else bank["singles"][index]
        exp = explanations["judges"][index] if kind == "judge" else explanations["singles"][index]
        if q["q"] != source["q"]:
            errors.append("%s 题干与原题不一致" % q["id"])
        if q["sourceAnswer"] != source["a"]:
            errors.append("%s 原答案不一致" % q["id"])
        if q["a"] < 0 or q["a"] >= len(q["o"]):
            errors.append("%s 答案索引越界" % q["id"])
        if q["p"] != exp["p"]:
            errors.append("%s 知识点与解析库不一致" % q["id"])
        if kind == "judge":
            if q["a"] != (0 if source["a"] == 1 else 1):
                errors.append("%s 判断题答案未转换为界面语义" % q["id"])
            if q["o"] != ["正确", "错误"]:
                errors.append("%s 判断题选项异常" % q["id"])
            if not q.get("why", "").strip():
                errors.append("%s 缺少判断依据" % q["id"])
            if source["a"] == 0 and len(q.get("fix", "").strip()) < 6:
                errors.append("%s 错误陈述缺少正确说法" % q["id"])
            if q.get("why") != exp.get("why", "") or q.get("fix") != exp.get("fix", ""):
                errors.append("%s 判断解析与解析库不一致" % q["id"])
        else:
            if q["o"] != list(source["o"]) or q["a"] != source["a"]:
                errors.append("%s 单选选项/答案与原题不一致" % q["id"])
            if len(q.get("opts", [])) != len(source["o"]):
                errors.append("%s 逐项解析条数不符" % q["id"])
            if q.get("opts") != exp.get("opts"):
                errors.append("%s 逐项解析与解析库不一致" % q["id"])
        if not q.get("topic") or not q.get("trap", "").strip():
            errors.append("%s 缺少知识点或易错原因" % q["id"])
    forced = set()
    overrides = load(OVERRIDES)
    for key in overrides.get("singles", {}):
        forced.add("S%04d" % int(key))
    for key in overrides.get("judges", {}):
        forced.add("J%04d" % int(key))
    missing = forced - set(q["id"] for q in questions)
    if missing:
        errors.append("人工复核的口径分歧题未全部入选：%s" % sorted(missing))
    return errors


def make_report(document):
    questions = document["questions"]
    features = Counter(f for q in questions for f in q["features"])
    topics = Counter(q["topic"] for q in questions)
    return {
        "generatedBy": "scripts/select-error-prone.py",
        "total": len(questions),
        "minScore": MIN_SCORE,
        "byKind": dict(Counter(q["kind"] for q in questions)),
        "byLevel": dict(Counter(q["level"] for q in questions)),
        "byTopic": dict(topics.most_common()),
        "featureCoverage": dict(features.most_common()),
        "scoreRange": [min(q["score"] for q in questions),
                       max(q["score"] for q in questions)],
        "forcedDisputedIds": [q["id"] for q in questions
                              if "口径分歧(人工复核)" in q["features"]],
        "top20": [{"id": q["id"], "score": q["score"], "topic": q["topic"],
                   "trap": q["trap"], "q": q["q"]} for q in questions[:20]],
    }


def main():
    check = "--check" in sys.argv
    document = build()
    errors = validate(document)
    if errors:
        print("校验失败：%d 项" % len(errors))
        for line in errors[:40]:
            print("  ", line)
        return 1
    if check:
        if not os.path.exists(TARGET):
            print("--check: 缺少 src/error-prone.json")
            return 1
        existing = load(TARGET)
        if existing != document:
            print("--check: src/error-prone.json 与筛选规则不一致，请重新生成")
            return 1
        print("check: src/error-prone.json 与筛选规则一致（500 题）")
        return 0
    save(TARGET, document)
    save(REPORT, make_report(document))
    report = make_report(document)
    print("生成 %s：%d 题（判断 %d / 单选 %d）" %
          (TARGET, document["count"], report["byKind"]["judge"],
           report["byKind"]["single"]))
    print("知识点覆盖：%d 类" % len(report["byTopic"]))
    for name, count in report["byTopic"].items():
        print("  %-22s %3d" % (name, count))
    print("易错分范围：%s" % report["scoreRange"])
    print("特征覆盖：%s" % report["featureCoverage"])
    return 0


if __name__ == "__main__":
    sys.exit(main())
