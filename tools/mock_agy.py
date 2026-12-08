# SPDX-License-Identifier: GPL-3.0-only
# Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
"""바꿈 자체 시험용 가짜 Antigravity CLI(agy). 어떤 서버에도 연결하지 않는다.

Bakkum.exe /selftest-net 이 작은 .cmd 파일을 거쳐 이 스크립트를 부른다.
- MOCK_AGY_MODE: 어떻게 굴지(아래 main 참고)
- MOCK_AGY_REPORT: 받은 요청에서 틀린 점과 본 것을 한 줄에 하나씩(JSON) 덧붙여 적는 파일
명령줄·작업 폴더·환경 변수·표준 입력이 바꿈이 보내기로 한 모양(Agent Client Protocol 1판: 한 줄에 JSON-RPC 하나)과 맞는지 본다.
"""
import base64
import json
import os
import sys
import time

# SelfTest.cs와 글자까지 같아야 한다
SYSTEM = "You are a test step: copy the page's text, nothing else."
PROMPT = "이 쪽의 글자를 그대로 옮겨 주세요."
PICTURES = [
    bytes([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 0xFF, 0xD9]),
    bytes([0xFF, 0xD8, 0xFF, 0xE0, 5, 6, 7, 8, 0xFF, 0xD9]),
]
ANSWER = "안녕하세요"
SESSION = "mock-session-1"

# 로그인 계정 대신 키·클라우드 프로젝트로 돌게 만드는 변수. 바꿈이 빼고 불러야 한다.
KEY_VARS = [
    "GEMINI_API_KEY", "GOOGLE_API_KEY", "GOOGLE_GEMINI_BASE_URL", "AGY_ADC_AUTH",
    "GOOGLE_CLOUD_PROJECT", "GOOGLE_CLOUD_QUOTA_PROJECT", "GOOGLE_CLOUD_LOCATION", "GOOGLE_GENAI_USE_VERTEXAI",
]

TIERS = {"free": "g1-free-tier", "ultra": "g1-ultra-tier", "strange": "enterprise-standard"}


def report(**item):
    path = os.environ.get("MOCK_AGY_REPORT")
    if path:
        with open(path, "a", encoding="utf-8") as f:
            f.write(json.dumps(item, ensure_ascii=False) + "\n")


def fail(message):
    report(fail=message)


def out(obj):
    sys.stdout.buffer.write((json.dumps(obj, ensure_ascii=False) + "\n").encode("utf-8"))
    sys.stdout.buffer.flush()


def answer(msg, result):
    out({"jsonrpc": "2.0", "id": msg.get("id"), "result": result})


def error(msg, code, message, data=None):
    e = {"code": code, "message": message}
    if data is not None:
        e["data"] = data
    out({"jsonrpc": "2.0", "id": msg.get("id"), "error": e})


def update(body):
    out({"jsonrpc": "2.0", "method": "session/update", "params": {"sessionId": SESSION, "update": body}})


def read():
    """한 줄을 읽어 JSON으로. 입력이 끝났으면 None."""
    raw = sys.stdin.buffer.readline()
    if not raw:
        return None
    if raw.startswith(b"\xef\xbb\xbf"):
        fail("stdin starts with a UTF-8 BOM")
        raw = raw[3:]
    try:
        return json.loads(raw.decode("ascii"))
    except Exception as e:
        fail("stdin line is not ASCII JSON (%s)" % type(e).__name__)
        return {}


def check_initialize(msg):
    p = msg.get("params") or {}
    if msg.get("jsonrpc") != "2.0" or not isinstance(msg.get("id"), int):
        fail("initialize is not a JSON-RPC 2.0 request with a number id")
    if p.get("protocolVersion") != 1:
        fail("protocolVersion is not 1")
    caps = p.get("clientCapabilities") or {}
    fs = caps.get("fs") or {}
    if fs.get("readTextFile") is not False or fs.get("writeTextFile") is not False:
        fail("client offers file access")
    if caps.get("terminal") is not False:
        fail("client offers a terminal")
    if (p.get("clientInfo") or {}).get("name") != "bakkum":
        fail("clientInfo.name is not bakkum")


def check_new(msg):
    p = msg.get("params") or {}
    if os.path.normcase(os.path.abspath(p.get("cwd") or "x")) != os.path.normcase(os.getcwd()):
        fail("session/new cwd is not the working folder: " + repr(p.get("cwd")))
    if p.get("mcpServers") != []:
        fail("session/new mcpServers is not an empty list")


def check_prompt(msg, pictures):
    p = msg.get("params") or {}
    if p.get("sessionId") != SESSION:
        fail("session/prompt has the wrong sessionId")
    blocks = p.get("prompt")
    if not isinstance(blocks, list) or len(blocks) != len(pictures) + 1:
        fail("prompt is not %d blocks" % (len(pictures) + 1))
        return
    for i, pic in enumerate(pictures):
        b = blocks[i] if isinstance(blocks[i], dict) else {}
        if b.get("type") != "image" or b.get("mimeType") != "image/jpeg":
            fail("image block %d has the wrong shape" % i)
        elif base64.b64decode(b.get("data", "")) != pic:
            fail("image block %d has the wrong bytes" % i)
    last = blocks[-1] if isinstance(blocks[-1], dict) else {}
    if last.get("type") != "text" or last.get("text") != SYSTEM + "\n\n" + PROMPT:
        fail("last block is not the guide and the question")


def main():
    args = sys.argv[1:]
    mode = os.environ.get("MOCK_AGY_MODE", "ok")
    report(pid=os.getpid(), mode=mode, argv=args)

    if mode == "old":
        # 옛 버전: acp를 모른다
        sys.stderr.write("error: unknown command 'acp'\n")
        return 1
    if mode == "nosandbox" and "--sandbox" in args:
        sys.stderr.write("Error: the sandbox is not available on this system\n")
        return 1
    wanted = ["acp", "--disable-telemetry"] if mode == "nosandbox" else ["acp", "--sandbox", "--disable-telemetry"]
    if args != wanted:
        fail("arguments: " + repr(args))
    for name in KEY_VARS:
        if os.environ.get(name):
            fail("environment still has " + name)
    if os.listdir(os.getcwd()):
        fail("working folder is not empty")

    # 진짜 프로그램처럼 JSON이 아닌 줄도 섞어 낸다
    sys.stdout.buffer.write(b"mock agy starting\n")
    sys.stdout.buffer.flush()

    mode_set = False
    while True:
        msg = read()
        if msg is None:
            return 0
        method = msg.get("method")
        if method == "initialize":
            check_initialize(msg)
            if mode == "hang_start":
                time.sleep(60)
                return 0
            answer(msg, {
                "protocolVersion": 1,
                "agentCapabilities": {"loadSession": True, "promptCapabilities": {"image": mode != "noimage", "audio": False, "embeddedContext": True}},
                "agentInfo": {"name": "antigravity", "title": "Antigravity", "version": "9.9.9-mock"},
                "authMethods": [{"id": "oauth-personal", "name": "Sign in with Google"}],
            })
        elif method == "session/new":
            check_new(msg)
            if mode == "signedout":
                error(msg, -32000, "Authentication required")
                continue
            if mode == "blocked_start":
                error(msg, -32603, "Internal error", {"message": "PERMISSION_DENIED: TOS_VIOLATION"})
                continue
            result = {"sessionId": SESSION}
            if mode != "metered":
                result["_meta"] = {"antigravity": {"tier": {"id": TIERS.get(mode, "g1-pro-tier"), "name": "mock"}}}
            if mode in ("auto", "auto_stuck"):
                result["modes"] = {"currentModeId": "auto", "availableModes": [
                    {"id": "default", "name": "Default"}, {"id": "auto", "name": "Auto"}]}
            answer(msg, result)
        elif method == "session/set_mode":
            p = msg.get("params") or {}
            if p.get("sessionId") != SESSION or p.get("modeId") != "default":
                fail("session/set_mode params: " + repr(p))
            mode_set = True
            report(set_mode=True)
            if mode == "auto_stuck":
                error(msg, -32602, "Invalid params")
            else:
                answer(msg, {})
        elif method == "session/cancel":
            report(cancel=True)
        elif method == "session/prompt":
            report(prompt=True)
            check_prompt(msg, [] if mode == "text_only" else PICTURES)
            if mode == "auto" and not mode_set:
                fail("prompt came before session/set_mode default")
            code = prompt(msg, mode)
            if code is not None:
                return code
        elif method is None and "id" in msg:
            # 우리가 물은 것(권한 등)에 바꿈이 준 답
            report(reply=msg.get("result"), reply_error=(msg.get("error") or {}).get("code"))
        elif method is not None:
            fail("unexpected method: " + repr(method))


def prompt(msg, mode):
    """끝낼 때는 끝 코드, 계속 읽을 때는 None."""
    if mode == "hang":
        return None   # 답하지 않는다(취소 알림은 계속 받는다)
    if mode == "exit_mid":
        sys.stderr.write("fatal: something broke\n")
        return 1
    if mode == "tool":
        update({"sessionUpdate": "tool_call", "toolCallId": "call_1", "title": "Reading mock.txt", "kind": "read", "status": "pending"})
        time.sleep(60)
        return 0
    if mode == "permission":
        out({"jsonrpc": "2.0", "id": 7001, "method": "session/request_permission", "params": {
            "sessionId": SESSION, "toolCall": {"toolCallId": "call_1", "title": "Run a command", "kind": "execute"},
            "options": [
                {"optionId": "allow-once", "name": "Allow once", "kind": "allow_once"},
                {"optionId": "allow-always", "name": "Always allow", "kind": "allow_always"},
                {"optionId": "reject-always", "name": "Never", "kind": "reject_always"},
                {"optionId": "reject-once", "name": "Reject", "kind": "reject_once"},
            ]}})
        return None   # 답을 읽고 적은 뒤, 꺼질 때까지 남는다
    if mode == "ask_file":
        out({"jsonrpc": "2.0", "id": "req-1", "method": "fs/read_text_file", "params": {"sessionId": SESSION, "path": "C:\\mock.txt"}})
        return None
    if mode == "limit":
        error(msg, -32603, "Internal error", {"message": "RESOURCE_EXHAUSTED: quota exceeded for this week"})
        return None
    if mode == "blocked":
        error(msg, -32603, "Internal error", {"message": "PERMISSION_DENIED: TOS_VIOLATION"})
        return None
    if mode == "too_long":
        error(msg, -32603, "The input token count exceeds the maximum number of tokens allowed")
        return None
    if mode == "signedout_late":
        error(msg, -32000, "Authentication required")
        return None
    if mode == "busy":
        error(msg, -32603, "The model is overloaded. Please try again later.")
        return None
    if mode == "strange_error":
        error(msg, -32603, "Internal error")
        return None

    # 생각·계획·명령 목록 같은 다른 알림은 답 글이 아니다
    update({"sessionUpdate": "available_commands_update", "availableCommands": []})
    update({"sessionUpdate": "agent_thought_chunk", "content": {"type": "text", "text": "생각하는 중(답에 들어가면 안 됨)"}})
    update({"sessionUpdate": "plan", "entries": []})
    if mode == "refusal":
        answer(msg, {"stopReason": "refusal"})
        return None
    if mode == "empty":
        answer(msg, {"stopReason": "end_turn"})
        return None
    for part in (ANSWER[:2], ANSWER[2:]):
        update({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": part}})
    answer(msg, {"stopReason": "max_tokens" if mode == "max_tokens" else "end_turn"})
    if mode == "slow_exit":
        time.sleep(60)   # 답은 줬는데 입력이 닫혀도 끝나지 않는다
    return None


if __name__ == "__main__":
    sys.exit(main())
