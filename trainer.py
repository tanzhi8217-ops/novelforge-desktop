"""Offline supervised fine-tuning and inference for the NovelForge desktop app."""

import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import random
import sys
import tempfile

os.environ["HF_HUB_OFFLINE"] = "1"
os.environ["HF_HUB_DISABLE_TELEMETRY"] = "1"
os.environ["TOKENIZERS_PARALLELISM"] = "false"

import torch
from peft import LoraConfig, PeftModel, TaskType, get_peft_model
from transformers import AutoModelForCausalLM, AutoTokenizer


def data(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def dump(path, value):
    Path(path).write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding="utf-8")


def report(message):
    print(json.dumps({"message": message}, ensure_ascii=False), flush=True)


def open_base(path):
    report("正在读取本地基础模型…")
    tokenizer = AutoTokenizer.from_pretrained(path, local_files_only=True, trust_remote_code=False)
    model = AutoModelForCausalLM.from_pretrained(
        path, local_files_only=True, trust_remote_code=False,
        use_safetensors=True, torch_dtype=torch.float32,
    )
    return tokenizer, model


def encode_prompt(tokenizer, prompt):
    return tokenizer.apply_chat_template(
        [{"role": "system", "content": "你是中文小说作者。根据要求直接写出正文。"},
         {"role": "user", "content": prompt}],
        add_generation_prompt=True, tokenize=True,
    )


def passages(tokenizer, samples):
    groups = []
    for row in samples:
        tokens = tokenizer.encode(row["Text"], add_special_tokens=False)
        hints = str(row.get("Instruction") or "写一段符合样稿文风的小说正文。")[:400]
        items = []
        for start in range(0, len(tokens), 72):
            target = tokens[start:start + 72]
            if len(target) < 8:
                continue
            request = hints
            if start:
                prior = tokenizer.decode(tokens[max(0, start - 36):start])
                request += "\n续写这段小说：" + prior
            prefix = encode_prompt(tokenizer, request)[-110:]
            if start + len(target) == len(tokens):
                target.append(tokenizer.eos_token_id)
            items.append((prefix + target, [-100] * len(prefix) + target))
        if items:
            groups.append(items)
    return groups


def loss(model, example):
    ids, labels = example
    return model(
        input_ids=torch.tensor([ids]),
        labels=torch.tensor([labels]),
        use_cache=False,
    ).loss


def score(model, items):
    if not items:
        return None
    model.eval()
    with torch.inference_mode():
        return round(sum(float(loss(model, item)) for item in items) / len(items), 5)


def training(request, tokenizer, base):
    samples = request["Samples"]
    steps = int(request["Steps"])
    if not 1 <= steps <= 200:
        raise ValueError("训练步数需要在 1 到 200 之间。")
    groups = passages(tokenizer, samples)
    if not groups:
        raise ValueError("样本文字太少。请先收录一段完整的小说正文。")
    rng = random.Random(1919)
    rng.shuffle(groups)
    heldout = groups.pop()[:4] if len(groups) >= 5 else []
    # Keep updates distributed among source documents, even when one chapter is much longer.
    for group in groups:
        rng.shuffle(group)
    train = [group[i] for i in range(max(map(len, groups))) for group in groups if i < len(group)]
    parent = request.get("Adapter")
    if parent:
        model = PeftModel.from_pretrained(base, parent, is_trainable=True)
    else:
        model = get_peft_model(base, LoraConfig(
            task_type=TaskType.CAUSAL_LM, r=8, lora_alpha=16, lora_dropout=0.0,
            target_modules=["q_proj", "v_proj"],
        ))
    before = score(model, heldout)
    initial = {name: p.detach().clone() for name, p in model.named_parameters() if p.requires_grad}
    optimizer = torch.optim.AdamW([p for p in model.parameters() if p.requires_grad], lr=2e-4, weight_decay=0)
    losses = []
    model.train()
    for step in range(steps):
        optimizer.zero_grad(set_to_none=True)
        value = loss(model, train[step % len(train)])
        number = float(value.detach())
        if not math.isfinite(number):
            raise ValueError("训练损失异常，这一轮未保存。")
        value.backward()
        torch.nn.utils.clip_grad_norm_(optimizer.param_groups[0]["params"], 1.0)
        optimizer.step()
        losses.append(number)
        report(f"训练 {step + 1}/{steps} · loss {number:.3f}")
    changed = sum(int(torch.count_nonzero(p.detach() != initial[name]))
                  for name, p in model.named_parameters() if name in initial)
    if not changed:
        raise RuntimeError("训练未产生权重变化，这一轮未保存。")
    after = score(model, heldout)
    destination = Path(request["Destination"])
    if destination.exists():
        raise FileExistsError("版本已存在。")
    destination.parent.mkdir(parents=True, exist_ok=True)
    metadata = {
        "Id": destination.name,
        "Name": request["Name"],
        "Parent": Path(parent).name if parent else "",
        "BaseRevision": request["Revision"],
        "Samples": len(samples), "TrainPassages": len(train), "Steps": len(losses),
        "DataHash": hashlib.sha256(json.dumps(samples, ensure_ascii=False, sort_keys=True).encode()).hexdigest(),
        "LastLoss": round(losses[-1], 5), "ChangedWeights": changed,
        "ValidationBefore": before, "ValidationAfter": after,
    }
    with tempfile.TemporaryDirectory(prefix=".partial-", dir=destination.parent) as staging:
        payload = Path(staging, "checkpoint")
        model.save_pretrained(payload, safe_serialization=True)
        dump(payload / "version.json", metadata)
        payload.rename(destination)
    return metadata


def generate(model, tokenizer, prompt, max_tokens, sample=False):
    token_ids = encode_prompt(tokenizer, prompt)
    if len(token_ids) > 3072:
        # Retain instructions and recent context at both ends of long book prompts.
        token_ids = token_ids[:1536] + token_ids[-1536:]
    inputs = torch.tensor([token_ids])
    options = {"do_sample": False}
    if sample:
        options = {"do_sample": True, "temperature": 0.8, "top_p": 0.9}
    with torch.inference_mode():
        result = model.eval().generate(
            input_ids=inputs, attention_mask=torch.ones_like(inputs), max_new_tokens=max_tokens,
            repetition_penalty=1.08, pad_token_id=tokenizer.eos_token_id, **options,
        )
    return tokenizer.decode(result[0, len(token_ids):], skip_special_tokens=True).strip()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("request")
    parser.add_argument("result")
    args = parser.parse_args()
    request = data(args.request)
    torch.set_num_threads(max(1, min(request.get("Threads", 8), os.cpu_count() or 1)))
    torch.manual_seed(1919)
    tokenizer, base = open_base(request["Model"])
    if request["Action"] == "train":
        result = training(request, tokenizer, base)
    else:
        report("正在生成试写稿…")
        model = PeftModel.from_pretrained(base, request["Adapter"]) if request.get("Adapter") else base
        max_tokens = max(1, min(1536, int(request.get("MaxTokens", 192))))
        if request["Action"] == "compare":
            with model.disable_adapter():
                original = generate(model, tokenizer, request["Prompt"], max_tokens)
            updated = generate(model, tokenizer, request["Prompt"], max_tokens)
            result = {"Baseline": original, "Text": updated}
        else:
            result = {"Text": generate(model, tokenizer, request["Prompt"], max_tokens, sample=True)}
    dump(args.result, result)


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        print(str(error), file=sys.stderr, flush=True)
        sys.exit(1)

