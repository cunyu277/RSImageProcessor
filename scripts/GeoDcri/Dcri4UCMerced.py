#!/usr/bin/env python3
# -*- coding: utf-8 -*-

"""
批量为数据集中所有 LR_x* 目录里的图像生成描述文本：
- 输入：train/val/test 下的 LR_x2, LR_x3, LR_x4 ... 目录
- 输出：同层新建 LR_Text_x*，每张图片生成同名 .txt
- 模型：默认 qwen3-vl-plus（可用参数覆盖）
- 接口：POST /v1/image/upload_and_chat （multipart）
- 新增：断点续跑 + 日志持久化（CSV/JSON 汇总）
"""

import os
import sys
import json
import time
import csv
import uuid
import argparse
import pathlib
from typing import List, Tuple, Optional, Dict
from concurrent.futures import ThreadPoolExecutor, as_completed

import requests


# ========= 默认配置（可被命令行覆盖） =========
DEFAULT_BASE_URL = "http://localhost:8080"
DEFAULT_API_PATH = "/v1/image/upload_and_chat"
DEFAULT_TOKEN = "sk-REPLACE_WITH_YOUR_TOKEN"
DEFAULT_MODEL = "qwen3-vl-plus"
DEFAULT_PROMPT = (
    "请为这张图像生成客观、简洁的中文描述：概述主要场景/目标/结构，"
    "若有明显异常或潜在风险请简述。"
)
DEFAULT_WORKERS = 4
DEFAULT_TIMEOUT = 180
DEFAULT_RETRIES = 3
# =========================================

IMG_EXTS = {".tif", ".tiff", ".jpg", ".jpeg", ".png", ".bmp", ".webp"}


def now() -> str:
    return time.strftime("%H:%M:%S")


def ts_iso() -> str:
    return time.strftime("%Y-%m-%dT%H:%M:%S")


def log(msg: str) -> None:
    print(f"[{now()}] {msg}")


def is_lr_dir(name: str) -> bool:
    """是否 LR_x* 目录"""
    n = name.lower()
    return n.startswith("lr_x") and len(n) >= 5


def map_lr_to_text_dir(lr_dir_name: str) -> str:
    """LR_x* -> LR_Text_x*（兼容大小写）"""
    if lr_dir_name.startswith("LR_"):
        return lr_dir_name.replace("LR_", "LR_Text_", 1)
    if lr_dir_name.startswith("lr_"):
        return lr_dir_name.replace("lr_", "LR_Text_", 1)
    # 容错：若不是严格 LR_ 前缀，也尽量替换
    return lr_dir_name.replace("LR", "LR_Text", 1)


def find_lr_dirs(dataset_root: pathlib.Path,
                 split_filter: Optional[List[str]] = None) -> List[pathlib.Path]:
    """在 train/val/test 下搜集所有 LR_x* 目录；可用 --split 过滤"""
    splits = ["train", "val", "test"]
    if split_filter:
        split_filter = [s.lower() for s in split_filter]
        splits = [s for s in splits if s.lower() in split_filter]

    lr_dirs: List[pathlib.Path] = []
    for split in splits:
        split_dir = dataset_root / split
        if not split_dir.exists():
            continue
        for child in split_dir.iterdir():
            if child.is_dir() and is_lr_dir(child.name):
                lr_dirs.append(child)
    return sorted(lr_dirs)


def list_images(dir_path: pathlib.Path) -> List[pathlib.Path]:
    """列出目录下支持的所有图像文件（非递归）"""
    files = [p for p in dir_path.iterdir() if p.is_file() and p.suffix.lower() in IMG_EXTS]
    files.sort()
    return files


def robust_extract_text(resp_json: Dict) -> str:
    """
    从 OpenAI 风格响应中尽量提取文本：
    - choices[0].message.content 可能是 str，或由多段 {"type":"text"} 组成的 list
    - 兼容 choices[0].text
    - 兜底整体 JSON 文本
    """
    try:
        choices = resp_json.get("choices") or []
        if not choices:
            return json.dumps(resp_json, ensure_ascii=False)

        c0 = choices[0]
        # 1) 新式：message.content
        msg = c0.get("message") or {}
        content = msg.get("content")
        if isinstance(content, str):
            return content.strip()
        if isinstance(content, list):
            texts = []
            for part in content:
                if isinstance(part, dict) and part.get("type") == "text":
                    t = part.get("text") or ""
                    if t:
                        texts.append(t)
            if texts:
                return "\n".join(texts).strip()

        # 2) 旧式：choices[0].text
        alt = c0.get("text")
        if isinstance(alt, str) and alt.strip():
            return alt.strip()

        return json.dumps(resp_json, ensure_ascii=False)
    except Exception:
        return json.dumps(resp_json, ensure_ascii=False)


def call_upload_and_chat(
    api_url: str,
    token: str,
    model: str,
    prompt: str,
    img_path: pathlib.Path,
    timeout: int,
    max_retries: int,
) -> Tuple[bool, str]:
    """
    调用 /v1/image/upload_and_chat，返回 (success, text_or_error)
    - multipart 上传文件 + 表单 prompt/model/stream=false
    """
    headers = {"Authorization": f"Bearer {token}"}
    data = {"prompt": prompt, "model": model, "stream": "false"}

    for attempt in range(1, max_retries + 1):
        try:
            with img_path.open("rb") as f:
                files = {"image": (img_path.name, f)}
                resp = requests.post(api_url, headers=headers, files=files, data=data, timeout=timeout)

            if resp.status_code == 200:
                try:
                    js = resp.json()
                except Exception:
                    return False, f"Invalid JSON response: {resp.text[:300]}"
                return True, robust_extract_text(js)
            else:
                err = f"HTTP {resp.status_code}: {resp.text[:300]}"
                log(f"⚠️ {img_path.name} 请求失败（{attempt}/{max_retries}）：{err}")
        except Exception as e:
            log(f"⚠️ {img_path.name} 异常（{attempt}/{max_retries}）：{e}")

        # 指数退避
        if attempt < max_retries:
            time.sleep(min(2 ** attempt, 8))

    return False, f"请求失败超过 {max_retries} 次"


# ============ 日志 & 断点续跑工具类 ============
class RunLogger:
    CSV_NAME = "runs.csv"
    RUN_SUMMARY = "run_summary.json"
    FAILED_JSON = "failed.json"

    def __init__(self, log_dir: pathlib.Path, run_id: str, resume: bool):
        self.log_dir = log_dir
        self.run_id = run_id
        self.resume = resume
        self.csv_path = log_dir / self.CSV_NAME
        self.failed_path = log_dir / self.FAILED_JSON
        self.summary_path = log_dir / self.RUN_SUMMARY

        self.log_dir.mkdir(parents=True, exist_ok=True)
        self._init_csv()

        # 历史成功集（用于 --resume 跳过）
        self._historical_success = set()
        if resume and self.csv_path.exists():
            try:
                with self.csv_path.open("r", encoding="utf-8", newline="") as f:
                    reader = csv.DictReader(f)
                    for row in reader:
                        if row.get("status") == "ok":
                            key = self._make_key(row.get("split"), row.get("lr_dir"), row.get("filename"))
                            self._historical_success.add(key)
            except Exception as e:
                log(f"⚠️ 读取历史 CSV 失败（忽略）：{e}")

        # 汇总计数
        self.total_ok = 0
        self.total_fail = 0
        self.total_skip = 0
        self.total_dry = 0
        self.start_ts = time.time()
        self.fail_list = []  # (split, lr_dir, filename, message)

    def _init_csv(self):
        """创建 CSV 并写入表头（若不存在）"""
        if not self.csv_path.exists():
            with self.csv_path.open("w", encoding="utf-8", newline="") as f:
                writer = csv.writer(f)
                writer.writerow([
                    "run_id", "timestamp", "split", "lr_dir",
                    "filename", "stem", "ext", "txt_path",
                    "status", "message", "duration_ms"
                ])

    @staticmethod
    def _make_key(split: Optional[str], lr_dir: Optional[str], filename: Optional[str]) -> str:
        return f"{(split or '').lower()}|{(lr_dir or '').lower()}|{(filename or '').lower()}"

    def already_done(self, split: str, lr_dir: str, filename: str) -> bool:
        if not self.resume:
            return False
        key = self._make_key(split, lr_dir, filename)
        return key in self._historical_success

    def append_row(self, split: str, lr_dir: str, img: pathlib.Path,
                   txt_path: pathlib.Path, status: str, message: str, duration_ms: int):
        with self.csv_path.open("a", encoding="utf-8", newline="") as f:
            writer = csv.writer(f)
            writer.writerow([
                self.run_id, ts_iso(), split, lr_dir,
                img.name, img.stem, img.suffix.lower(), str(txt_path),
                status, message, duration_ms
            ])

        # 更新计数
        if status == "ok":
            self.total_ok += 1
        elif status == "fail":
            self.total_fail += 1
            self.fail_list.append([split, lr_dir, img.name, message])
        elif status == "skip_exists":
            self.total_skip += 1
        elif status == "dry_run":
            self.total_dry += 1

    def dump_folder_summary(self, folder_summary_path: pathlib.Path, stats: Dict):
        try:
            with folder_summary_path.open("w", encoding="utf-8") as f:
                json.dump(stats, f, ensure_ascii=False, indent=2)
        except Exception as e:
            log(f"⚠️ 写入 folder_summary 失败：{e}")

    def finalize(self):
        elapsed = time.time() - self.start_ts
        summary = {
            "run_id": self.run_id,
            "timestamp": ts_iso(),
            "elapsed_sec": round(elapsed, 3),
            "total_ok": self.total_ok,
            "total_fail": self.total_fail,
            "total_skip": self.total_skip,
            "total_dry": self.total_dry,
            "failed": [
                {"split": s, "lr_dir": d, "filename": fn, "message": msg}
                for s, d, fn, msg in self.fail_list
            ]
        }
        try:
            with self.summary_path.open("w", encoding="utf-8") as f:
                json.dump(summary, f, ensure_ascii=False, indent=2)
            with self.failed_path.open("w", encoding="utf-8") as f:
                json.dump(summary["failed"], f, ensure_ascii=False, indent=2)
        except Exception as e:
            log(f"⚠️ 写入运行汇总失败：{e}")


# ============ 主处理流程 ============
def process_one_image(
    api_url: str,
    token: str,
    model: str,
    prompt: str,
    img_path: pathlib.Path,
    out_dir: pathlib.Path,
    timeout: int,
    retries: int,
    overwrite: bool,
    dry_run: bool,
    runlog: RunLogger,
    split_name: str,
    lr_dir_name: str,
) -> Tuple[pathlib.Path, bool, Optional[str], str]:
    """
    单图处理：生成描述并写 .txt；返回 (img_path, success, error_message, status)
    status in {"ok","skip_exists","dry_run","fail"}
    """
    out_dir.mkdir(parents=True, exist_ok=True)
    out_txt = out_dir / (img_path.stem + ".txt")

    # 断点续跑：若历史已 ok，则直接跳过（除非 overwrite）
    if not overwrite and runlog.already_done(split_name, lr_dir_name, img_path.name):
        runlog.append_row(split_name, lr_dir_name, img_path, out_txt, "skip_exists",
                          "resume: already ok in history", 0)
        return img_path, True, "resume 跳过", "skip_exists"

    # 已有结果也跳过（幂等）
    if out_txt.exists() and not overwrite:
        runlog.append_row(split_name, lr_dir_name, img_path, out_txt, "skip_exists",
                          "file exists", 0)
        return img_path, True, "已存在，跳过", "skip_exists"

    if dry_run:
        runlog.append_row(split_name, lr_dir_name, img_path, out_txt, "dry_run",
                          "no request sent", 0)
        return img_path, True, "dry-run 不实际调用接口", "dry_run"

    t0 = time.time()
    ok, result = call_upload_and_chat(
        api_url=api_url,
        token=token,
        model=model,
        prompt=prompt,
        img_path=img_path,
        timeout=timeout,
        max_retries=retries,
    )
    dur_ms = int((time.time() - t0) * 1000)
    if ok:
        try:
            out_txt.write_text(result, encoding="utf-8")
            runlog.append_row(split_name, lr_dir_name, img_path, out_txt, "ok", "done", dur_ms)
            return img_path, True, "生成完成", "ok"
        except Exception as e:
            msg = f"写入失败：{e}"
            runlog.append_row(split_name, lr_dir_name, img_path, out_txt, "fail", msg, dur_ms)
            return img_path, False, msg, "fail"
    else:
        runlog.append_row(split_name, lr_dir_name, img_path, out_txt, "fail", result, dur_ms)
        return img_path, False, result, "fail"


def process_lr_dir(
    lr_dir: pathlib.Path,
    dataset_root: pathlib.Path,
    api_url: str,
    token: str,
    model: str,
    prompt: str,
    workers: int,
    timeout: int,
    retries: int,
    overwrite: bool,
    dry_run: bool,
    runlog: RunLogger,
) -> None:
    """
    处理一个 LR_x* 目录：输出到兄弟目录 LR_Text_x*，并写入 folder_summary.json
    """
    # split 名称（train/val/test）
    try:
        split_name = lr_dir.relative_to(dataset_root).parts[0]
    except Exception:
        split_name = "unknown"

    text_dir_name = map_lr_to_text_dir(lr_dir.name)
    out_dir = lr_dir.parent / text_dir_name
    images = list_images(lr_dir)
    if not images:
        log(f"❌ 空目录：{lr_dir}")
        return

    log(f"▶️ 开始 {lr_dir} -> {out_dir} | 共 {len(images)} 张 | workers={workers}")

    stats = {"folder": lr_dir.name, "split": split_name, "total": len(images),
             "ok": 0, "fail": 0, "skip": 0, "dry_run": 0, "start": ts_iso()}
    failures: List[Tuple[pathlib.Path, str]] = []

    with ThreadPoolExecutor(max_workers=max(1, workers)) as ex:
        futs = [
            ex.submit(
                process_one_image,
                api_url, token, model, prompt,
                img, out_dir, timeout, retries, overwrite, dry_run,
                runlog, split_name, lr_dir.name
            )
            for img in images
        ]
        for fut in as_completed(futs):
            img_path, ok, info, status = fut.result()
            if status == "ok":
                stats["ok"] += 1
                log(f"✅ {img_path.name} -> 生成完成")
            elif status == "skip_exists":
                stats["skip"] += 1
                log(f"⏭ {img_path.name} -> 跳过（已存在/历史已完成）")
            elif status == "dry_run":
                stats["dry_run"] += 1
                log(f"🧪 {img_path.name} -> dry-run")
            else:
                stats["fail"] += 1
                failures.append((img_path, info or "未知错误"))
                log(f"❌ {img_path.name} -> {info}")

    stats["end"] = ts_iso()
    stats["failures"] = [
        {"filename": p.name, "message": e} for p, e in failures
    ]

    # 写入每个目录的汇总
    folder_summary_path = out_dir / "folder_summary.json"
    runlog.dump_folder_summary(folder_summary_path, stats)

    log(f"📊 完成 {lr_dir.name} | 成功 {stats['ok']}/{stats['total']} | 失败 {stats['fail']} | 跳过 {stats['skip']}")


def main():
    parser = argparse.ArgumentParser(description="批量用 qwen3-vl-plus 为 LR_* 图像生成描述文本（含断点续跑与日志持久化）")
    parser.add_argument("dataset_root", type=str, help="数据集根目录（包含 train/val/test）")

    # 基础参数
    parser.add_argument("--base_url", type=str, default=DEFAULT_BASE_URL, help="服务地址（含端口），如 http://localhost:8080")
    parser.add_argument("--api_path", type=str, default=DEFAULT_API_PATH, help="API 路径，默认 /v1/image/upload_and_chat")
    parser.add_argument("--token", type=str, default=DEFAULT_TOKEN, help="鉴权 Token（部署时配置的 sk-...）")
    parser.add_argument("--model", type=str, default=DEFAULT_MODEL, help="模型名称（默认 qwen3-vl-plus）")
    parser.add_argument("--prompt", type=str, default=DEFAULT_PROMPT, help="固定提示词（全局一致）")

    # 性能与稳健性
    parser.add_argument("--workers", type=int, default=DEFAULT_WORKERS, help="并发线程数")
    parser.add_argument("--timeout", type=int, default=DEFAULT_TIMEOUT, help="单请求超时（秒）")
    parser.add_argument("--retries", type=int, default=DEFAULT_RETRIES, help="失败重试次数")

    # 行为控制
    parser.add_argument("--overwrite", action="store_true", help="覆盖已存在的 .txt（默认跳过）")
    parser.add_argument("--dry_run", action="store_true", help="演练模式：不实际请求接口，仅打印流程")
    parser.add_argument("--split", type=str, nargs="*", choices=["train", "val", "test"],
                        help="只处理指定拆分（如 --split train val）")

    # 新增：日志持久化与断点续跑
    parser.add_argument("--log_dir", type=str, default=None,
                        help="日志目录（默认：dataset_root/_logs_qwen3）")
    parser.add_argument("--resume", action="store_true",
                        help="断点续跑：读取历史 CSV 并跳过已成功的图片")

    args = parser.parse_args()
    print(f"[DEBUG] token repr={repr(args.token)}  len={len(args.token)}")

    dataset_root = pathlib.Path(args.dataset_root).resolve()
    if not dataset_root.exists():
        log(f"❌ 路径不存在：{dataset_root}")
        sys.exit(1)

    api_url = args.base_url.rstrip("/") + args.api_path
    log(f"模型：{args.model}")
    log(f"接口：POST {api_url}")
    log(f"并发：{args.workers} | 超时：{args.timeout}s | 重试：{args.retries}")
    log(f"提示词：{args.prompt}")
    if args.dry_run:
        log("⚐ 启用 dry-run（不实际调用接口）")
    if args.overwrite:
        log("⚐ 启用 overwrite（覆盖已存在 .txt）")
    if args.split:
        log(f"仅处理拆分：{', '.join(args.split)}")

    # 日志目录与 run_id
    log_dir = pathlib.Path(args.log_dir) if args.log_dir else (dataset_root / "_logs_qwen3")
    run_id = uuid.uuid4().hex[:8]
    log(f"日志目录：{log_dir} | run_id={run_id} | resume={args.resume}")

    runlog = RunLogger(log_dir=log_dir, run_id=run_id, resume=args.resume)

    lr_dirs = find_lr_dirs(dataset_root, args.split)
    if not lr_dirs:
        log(f"⚠️ 未在 {dataset_root} 下找到任何 LR_x* 目录（train/val/test）")
        runlog.finalize()
        sys.exit(0)

    log(f"共发现 {len(lr_dirs)} 个 LR 目录\n")
    for lr_dir in lr_dirs:
        process_lr_dir(
            lr_dir=lr_dir,
            dataset_root=dataset_root,
            api_url=api_url,
            token=args.token,
            model=args.model,
            prompt=args.prompt,
            workers=args.workers,
            timeout=args.timeout,
            retries=args.retries,
            overwrite=args.overwrite,
            dry_run=args.dry_run,
            runlog=runlog,
        )

    runlog.finalize()
    log("✅ 全部处理完成！")


if __name__ == "__main__":
    main()

# python D:\SR\qwen3-reverse\GeoDcri\Dcri4UCMerced.py `
#   "D:\SR\qwen3-reverse\GeoDcri\dataset\UCMerced-dataset" `
#   --base_url "http://localhost:8080" `
#   --token sk-666 `
#   --model "qwen3-vl-plus" `
#   --prompt "describe the image in a paragraph" `
#   --workers 4 --timeout 180 --retries 3 `
#   --resume `
#   --log_dir "D:\SR\qwen3-reverse\GeoDcri\dataset\UCMerced-dataset\logs_UCM_qwen3"

# 效果不好，分辨率太低
# python D:\SR\qwen3-reverse\GeoDcri\Dcri4UCMerced.py "D:\SR\qwen3-reverse\GeoDcri\dataset\UCMerced-dataset" --base_url http://localhost:8080 --token sk-zhouhui1122444 --model qwen3-vl-plus --prompt "describe the image in a paragraph" --workers 4 --timeout 180 --retries 3 --resume --log_dir "D:\SR\qwen3-reverse\GeoDcri\dataset\UCMerced-dataset\logs_UCM_qwen3"

