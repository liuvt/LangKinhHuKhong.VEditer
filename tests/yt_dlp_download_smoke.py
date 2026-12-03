import http.server
import json
import os
import shutil
import socketserver
import subprocess
import tempfile
import threading


def main():
    root = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
    exe = os.path.join(root, "bin", "Release", "net8.0-windows", "LangKinhHuKhong.Editer.exe")
    ffmpeg = os.path.join(root, "Runtime", "ffmpeg.exe")
    ffprobe = os.path.join(root, "Runtime", "ffprobe.exe")
    assert os.path.isfile(exe), f"Missing exe: {exe}"

    d = tempfile.mkdtemp(prefix="lkhk_ytdlp_smoke_")
    try:
        www = os.path.join(d, "www")
        out_mp3_dir = os.path.join(d, "out_mp3")
        out_mp4_dir = os.path.join(d, "out_mp4")
        os.makedirs(www)
        os.makedirs(out_mp3_dir)
        os.makedirs(out_mp4_dir)

        # Create 3 source media clips (simulating 3 multi-imported links)
        for i, res in enumerate(["1280x720", "1920x1080", "854x480"], start=1):
            clip = os.path.join(www, f"media_item_{i}.mp4")
            subprocess.check_call(
                [
                    ffmpeg,
                    "-y",
                    "-loglevel",
                    "error",
                    "-f",
                    "lavfi",
                    "-i",
                    f"testsrc=s={res}:r=30:d=1.5",
                    "-f",
                    "lavfi",
                    "-i",
                    f"sine=f={330 + i * 110}:r=48000:d=1.5",
                    "-c:v",
                    "libx264",
                    "-pix_fmt",
                    "yuv420p",
                    "-c:a",
                    "aac",
                    "-b:a",
                    "192k",
                    clip,
                ]
            )

        class QuietHandler(http.server.SimpleHTTPRequestHandler):
            def __init__(self, *a, **kw):
                super().__init__(*a, directory=www, **kw)

            def log_message(self, *a):
                pass

        httpd = socketserver.ThreadingTCPServer(("127.0.0.1", 0), QuietHandler)
        port = httpd.server_address[1]
        server_thread = threading.Thread(target=httpd.serve_forever, daemon=True)
        server_thread.start()

        urls = [f"http://127.0.0.1:{port}/media_item_{i}.mp4" for i in (1, 2, 3)]

        # 1. Test 2-thread parallel MP3 Max Quality download of 3 links at once
        subprocess.check_call([exe, "--download", "mp3", "2", out_mp3_dir] + urls)
        mp3_files = sorted(f for f in os.listdir(out_mp3_dir) if f.endswith(".mp3"))
        assert len(mp3_files) == 3, f"Expected 3 MP3 files, got: {os.listdir(out_mp3_dir)}"
        assert not any(x.startswith(".lkhk_dl_") for x in os.listdir(out_mp3_dir)), "Temp dir leaked"

        for mf in mp3_files:
            info = json.loads(
                subprocess.check_output(
                    [
                        ffprobe,
                        "-v",
                        "error",
                        "-select_streams",
                        "a:0",
                        "-show_entries",
                        "stream=codec_name",
                        "-of",
                        "json",
                        os.path.join(out_mp3_dir, mf),
                    ],
                    text=True,
                )
            )
            assert info["streams"][0]["codec_name"] == "mp3", info

        # 2. Test 1-thread sequential MP4 Max Video Quality download
        subprocess.check_call([exe, "--download", "mp4", "1", out_mp4_dir, urls[1]])
        mp4_files = [f for f in os.listdir(out_mp4_dir) if f.endswith(".mp4")]
        assert len(mp4_files) == 1, f"Expected 1 MP4 file, got: {os.listdir(out_mp4_dir)}"
        vinfo = json.loads(
            subprocess.check_output(
                [
                    ffprobe,
                    "-v",
                    "error",
                    "-select_streams",
                    "v:0",
                    "-show_entries",
                    "stream=width,height",
                    "-of",
                    "json",
                    os.path.join(out_mp4_dir, mp4_files[0]),
                ],
                text=True,
            )
        )
        assert vinfo["streams"][0]["width"] == 1920 and vinfo["streams"][0]["height"] == 1080, vinfo

        httpd.shutdown()
        print("PASS: yt-dlp multi-link 2-thread MP3 (max quality) + 1-thread sequential MP4 (1080p max quality) verified")
    finally:
        shutil.rmtree(d, ignore_errors=True)


if __name__ == "__main__":
    main()
