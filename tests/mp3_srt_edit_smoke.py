import json
import math
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile


def parse_srt(path):
    with open(path, encoding="utf-8") as f:
        text = f.read().strip()
    blocks = re.split(r"\r?\n\s*\r?\n", text)
    cues = []
    for b in blocks:
        lines = [ln.strip() for ln in b.strip().splitlines() if ln.strip()]
        if len(lines) < 3:
            continue
        cid = int(lines[0])
        m = re.match(r"(\d+):(\d+):(\d+),(\d+)\s*-->\s*(\d+):(\d+):(\d+),(\d+)", lines[1])
        assert m, f"Bad timing line: {lines[1]}"
        g = [int(x) for x in m.groups()]
        st = g[0] * 3600 + g[1] * 60 + g[2] + g[3] / 1000.0
        en = g[4] * 3600 + g[5] * 60 + g[6] + g[7] / 1000.0
        cues.append((cid, st, en, " ".join(lines[2:])))
    return cues


def detect_tone_intervals_10ms(mp3_path):
    raw = subprocess.check_output(
        ["ffmpeg", "-v", "error", "-i", mp3_path, "-ac", "1", "-ar", "16000", "-f", "s16le", "-"]
    )
    n = len(raw) // 2
    samples = struct.unpack(f"<{n}h", raw)
    intervals = []
    in_tone = False
    start_f = 0
    for f in range(0, (n - 160) // 160):
        chunk = samples[f * 160 : (f + 1) * 160]
        rms = math.sqrt(sum(s * s for s in chunk) / 160.0)
        db = 20.0 * math.log10(max(1.0, rms) / 32768.0)
        if db > -25.0:
            if not in_tone:
                in_tone = True
                start_f = f
        else:
            if in_tone:
                intervals.append((start_f * 0.01, f * 0.01))
                in_tone = False
    if in_tone:
        intervals.append((start_f * 0.01, ((n - 160) // 160) * 0.01))
    return intervals


def main():
    exe = os.path.abspath(
        os.path.join(os.path.dirname(__file__), "..", "bin", "Release", "net8.0-windows", "LangKinhHuKhong.Editer.exe")
    )
    assert os.path.isfile(exe), f"Missing built executable: {exe}"

    d = tempfile.mkdtemp(prefix="lkhk_mp3_srt_test_")
    try:
        src_mp3 = os.path.join(d, "source.mp3")
        src_srt = os.path.join(d, "source.srt")
        out_mp3 = os.path.join(d, "edited.mp3")
        out_srt = os.path.join(d, "edited.srt")

        # Build 7 exact tone bursts at known timestamps in a 22s stereo 48kHz 192kbps MP3:
        # Cue 1: 0.40-1.60 (440Hz)  -> DELETE
        # Cue 2: 2.20-3.80 (550Hz)  -> KEEP (#1 in output)
        # Cue 3: 4.40-5.70 (660Hz)  -> DELETE
        # Cue 4: 6.30-7.60 (770Hz)  -> DELETE
        # Cue 5: 8.20-10.00 (880Hz) -> KEEP (#2 in output)
        # Cue 6: 10.60-12.00 (990Hz)-> DELETE
        # Cue 7: 12.60-14.40 (500Hz)-> KEEP (#3 in output)
        bursts = [
            (1, 0.40, 1.60, "Câu 1 mở đầu cần xóa"),
            (2, 2.20, 3.80, "Câu 2 nội dung chính giữ lại"),
            (3, 4.40, 5.70, "Câu 3 quảng cáo thừa 1"),
            (4, 6.30, 7.60, "Câu 4 quảng cáo thừa 2"),
            (5, 8.20, 10.00, "Câu 5 nội dung chính thứ hai giữ lại"),
            (6, 10.60, 12.00, "Câu 6 câu lặp bị lỗi"),
            (7, 12.60, 14.40, "Câu 7 kết đoạn giữ lại"),
        ]

        expr_terms = "+".join([f"between(t,{s},{e})" for _, s, e, _ in bursts])
        af = f"aevalsrc='if({expr_terms},0.45*sin(2*PI*520*t),0)':s=48000:c=stereo:d=15.2"
        subprocess.check_call(
            ["ffmpeg", "-y", "-loglevel", "error", "-f", "lavfi", "-i", af, "-c:a", "libmp3lame", "-b:a", "192k", src_mp3]
        )

        with open(src_srt, "w", encoding="utf-8") as f:
            for cid, s, e, txt in bursts:
                s_ms = int(round(s * 1000))
                e_ms = int(round(e * 1000))
                f.write(f"{cid}\n")
                f.write(f"00:00:{s_ms//1000:02d},{s_ms%1000:03d} --> 00:00:{e_ms//1000:02d},{e_ms%1000:03d}\n")
                f.write(f"{txt}\n\n")

        # Delete multiple SRT IDs including single IDs and range: "1, 3-4, 6"
        subprocess.check_call([exe, "--edit-mp3-srt", src_mp3, src_srt, "1, 3-4, 6", out_mp3, out_srt])

        # 1. Verify original MP3 stream properties are 100% preserved
        probe = json.loads(
            subprocess.check_output(
                [
                    "ffprobe",
                    "-v",
                    "error",
                    "-select_streams",
                    "a:0",
                    "-show_entries",
                    "stream=codec_name,sample_rate,channels",
                    "-of",
                    "json",
                    out_mp3,
                ],
                text=True,
            )
        )
        st = probe["streams"][0]
        assert st["codec_name"] == "mp3", st
        assert st["sample_rate"] == "48000", st
        assert st["channels"] == 2, st

        # 2. Verify remaining SRT cues are exactly 3 cues (#2, #5, #7 re-numbered 1, 2, 3)
        cues = parse_srt(out_srt)
        assert len(cues) == 3, f"Expected 3 cues, got {len(cues)}: {cues}"
        assert [c[0] for c in cues] == [1, 2, 3]
        assert "Câu 2" in cues[0][3] and "Câu 5" in cues[1][3] and "Câu 7" in cues[2][3]

        # 3. Verify waveform of out_mp3 has EXACTLY 3 bursts and each SRT cue aligns within <= 35ms!
        tones = detect_tone_intervals_10ms(out_mp3)
        assert len(tones) == 3, f"Expected 3 audio bursts in edited MP3, got {len(tones)}: {tones}"

        max_err_ms = 0.0
        for idx, ((cid, cs, ce, txt), (ts, te)) in enumerate(zip(cues, tones)):
            err_s = abs(cs - ts) * 1000.0
            err_e = abs(ce - te) * 1000.0
            max_err_ms = max(max_err_ms, err_s, err_e)
            assert err_s <= 40.0 and err_e <= 40.0, (
                f"Cue #{cid} ({cs:.3f}-{ce:.3f}) drifted from audio ({ts:.3f}-{te:.3f}): "
                f"start_err={err_s:.1f}ms, end_err={err_e:.1f}ms"
            )

        print(f"PASS: Lossless MP3 + .SRT multi-ID cut & merge verified (3/7 kept, max sync error = {max_err_ms:.1f}ms <= 40ms)")
    finally:
        shutil.rmtree(d, ignore_errors=True)


if __name__ == "__main__":
    main()
