"""The notes service's MCP endpoint (Auth-Core spec 0023): two tools over the notes of the agent's company.

Written by hand, not with an MCP SDK (plan 0023, M14): the endpoint is small, and the tests pin every header. It serves the revision
2026-07-28, where every request is on its own and names its version and method in headers, and, for older clients such as the MCP
Inspector, the revisions 2025-11-25 and 2025-06-18 without a session: `initialize`, then `tools/list` and `tools/call`, and no
`Mcp-Session-Id`.

The agent's token is read here and nowhere else, and it is never sent on to another service ("no token passthrough").
"""

import base64
import binascii
import json
import logging
import uuid
from collections.abc import Callable
from dataclasses import dataclass
from urllib.parse import urlsplit, urlunsplit

from auth_core_fastapi import AuthCore, AuthError, Principal, bearer_challenge, protected_resource_metadata
from fastapi import FastAPI, Request
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import JSONResponse, Response
from starlette.requests import ClientDisconnect
from starlette.types import ASGIApp, Receive, Scope, Send

log = logging.getLogger(__name__)

CURRENT = "2026-07-28"
LEGACY = "2025-11-25"
OLDER = (LEGACY, "2025-06-18")  # the revisions without a session that this endpoint still serves
SCOPES = ("notes:read", "notes:write")
MAX_BODY_BYTES = 16 * 1024
VERSION_KEY = "io.modelcontextprotocol/protocolVersion"
SERVER_INFO_KEY = "io.modelcontextprotocol/serverInfo"
SERVER_INFO = {"name": "notes", "version": "1.0.0"}
TTL_MS = 60_000
CACHE_SCOPE = "public"  # the tool list is the same for every caller (Step 1 checks the name against the schema)
ALLOWED_HEADERS = "Authorization, Content-Type, Accept, MCP-Protocol-Version, Mcp-Method, Mcp-Name"
PERMISSION_OF = {"list_notes": "notes:read", "create_note": "notes:write"}
TOOLS = [
    {
        "name": "list_notes",
        "title": "List notes",
        "description": "The notes of the company this agent is connected to, newest first.",
        "inputSchema": {"type": "object", "properties": {}, "additionalProperties": False},
    },
    {
        "name": "create_note",
        "title": "Create a note",
        "description": "Adds a note of 1 to 1000 characters to the company this agent is connected to.",
        "inputSchema": {
            "type": "object",
            "properties": {"text": {"type": "string", "minLength": 1, "maxLength": 1000}},
            "required": ["text"],
            "additionalProperties": False,
        },
    },
]


@dataclass(frozen=True)
class McpNotes:
    """What the tools do with the notes: given by the app, so that this module holds no query of its own."""

    list_notes: Callable[[uuid.UUID], list[dict]]
    add_note: Callable[[uuid.UUID, str, str], dict]
    valid_text: Callable[[object], bool]


def metadata_url(resource: str) -> str:
    """RFC 9728: the metadata's address puts /.well-known/oauth-protected-resource before the path of the resource."""
    parts = urlsplit(resource)
    return urlunsplit((parts.scheme, parts.netloc, "/.well-known/oauth-protected-resource" + parts.path, "", ""))


def install_mcp(
    app: FastAPI, *, auth: AuthCore, resource: str, issuer: str, origins: tuple[str, ...], notes: McpNotes
) -> None:
    mcp_path = urlsplit(resource).path
    metadata_path = urlsplit(metadata_url(resource)).path
    challenge_url = metadata_url(resource)
    document = protected_resource_metadata(resource, issuer, SCOPES)

    def refused(request: Request) -> Response:
        # RFC 6750 section 3.1: no error code when the request lacked authentication; section 3: a refused token gets invalid_token.
        # "sent" means a Bearer credential was sent (any value, valid or not), not that the token was valid.
        sent = any(value.lstrip().lower().startswith("bearer ") for value in request.headers.getlist("authorization"))
        challenge = bearer_challenge(challenge_url, "notes:read", error="invalid_token" if sent else None)
        return Response(status_code=401, headers={"WWW-Authenticate": challenge, "Cache-Control": "no-store"})

    def not_permitted(permission: str) -> Response:
        return JSONResponse(
            {"error": "insufficient_scope"},
            status_code=403,
            headers={
                "WWW-Authenticate": bearer_challenge(challenge_url, permission, error="insufficient_scope"),
                "Cache-Control": "no-store",
            },
        )

    @app.get(metadata_path)
    def resource_metadata():
        return JSONResponse(document, headers={"Cache-Control": "no-store"})

    @app.post(mcp_path)
    async def mcp(request: Request) -> Response:
        try:
            agent = await run_in_threadpool(auth.current_agent, request)
        except AuthError as error:
            if error.status_code == 401:
                return refused(request)
            raise  # 503 auth_unavailable: the app's handler answers it
        try:
            org_id = uuid.UUID(agent.org_id)
        except ValueError:
            return refused(request)
        message = await _message(request)
        if isinstance(message, Response):
            return message
        return await _dispatch(request, message, agent, org_id, notes, not_permitted)

    # Added last, so it is the outermost middleware: the Origin is checked before the token is read.
    app.add_middleware(_McpOrigins, mcp_path=mcp_path, metadata_path=metadata_path, origins=origins)


async def _message(request: Request) -> dict | Response:
    body = bytearray()
    try:
        async for chunk in request.stream():
            body += chunk
            if len(body) > MAX_BODY_BYTES:
                return _rpc_error(400, None, -32700, "The request is too large.", headers={"Connection": "close"})
    except ClientDisconnect:
        return _rpc_error(400, None, -32700, "The request ended early.")
    try:
        message = json.loads(bytes(body))
    except (ValueError, RecursionError):
        return _rpc_error(400, None, -32700, "Parse error.")
    if not isinstance(message, dict) or message.get("jsonrpc") != "2.0" or not isinstance(message.get("method"), str):
        return _rpc_error(400, _id_of(message), -32600, "Invalid request.")
    if "id" in message and _id_of(message) is None and not (message["id"] is None and message["method"].startswith("notifications/")):
        # MCP: a request's id is a string or an integer, never null (a notification may carry none)
        return _rpc_error(400, None, -32600, "Invalid request: an id is a string or an integer.")
    params = message.get("params", {})
    if not isinstance(params, dict):
        return _rpc_error(400, _id_of(message), -32600, "Invalid request.")
    return message


async def _dispatch(request, message, agent: Principal, org_id, notes: McpNotes, not_permitted) -> Response:
    method, params, request_id = message["method"], message.get("params", {}), _id_of(message)
    meta = params.get("_meta") if isinstance(params.get("_meta"), dict) else {}
    sent_version = request.headers.get("mcp-protocol-version")
    if method == "initialize" or VERSION_KEY not in meta:
        # The older revisions: the version header, when sent, must name one of them.
        if sent_version is not None and sent_version not in OLDER:
            return _version_error(request_id, sent_version)
        return await _older(method, params, request_id, "id" not in message, agent, org_id, notes, not_permitted)
    version = meta[VERSION_KEY]
    if not isinstance(version, str) or sent_version != version:
        return _rpc_error(400, request_id, -32020, "MCP-Protocol-Version must equal the version of the request.")
    if version != CURRENT:
        return _version_error(request_id, version)
    if request.headers.get("mcp-method") != method:
        return _rpc_error(400, request_id, -32020, "Mcp-Method must equal the method of the request.")
    if method == "tools/call" and _decoded(request.headers.get("mcp-name")) != params.get("name"):
        return _rpc_error(400, request_id, -32020, "Mcp-Name must equal the name of the tool.")
    if "id" not in message:
        return Response(status_code=202)  # a notification: nothing to answer
    if method == "server/discover":
        return _result(request_id, {
            "resultType": "complete",
            "supportedVersions": [CURRENT, *OLDER],
            "capabilities": {"tools": {}},
            "_meta": {SERVER_INFO_KEY: SERVER_INFO},
            "ttlMs": TTL_MS,
            "cacheScope": CACHE_SCOPE,
        })
    if method == "tools/list":
        return _result(request_id, {"resultType": "complete", "tools": TOOLS, "ttlMs": TTL_MS, "cacheScope": CACHE_SCOPE})
    if method == "tools/call":
        return await _call(params, request_id, agent, org_id, notes, not_permitted, complete=True)
    return _rpc_error(404, request_id, -32601, "Method not found.")


async def _older(method, params, request_id, notification: bool, agent, org_id, notes, not_permitted) -> Response:
    if notification or (request_id is None and method.startswith("notifications/")):  # a notification is never answered, nor run
        return Response(status_code=202)
    if method == "initialize":
        asked = params.get("protocolVersion")
        return _result(request_id, {
            "protocolVersion": asked if asked in OLDER else LEGACY,
            "capabilities": {"tools": {}},
            "serverInfo": SERVER_INFO,
        })
    if method == "ping":
        return _result(request_id, {})
    if method == "tools/list":
        return _result(request_id, {"tools": TOOLS})
    if method == "tools/call":
        return await _call(params, request_id, agent, org_id, notes, not_permitted, complete=False)
    return _rpc_error(200, request_id, -32601, "Method not found.")


async def _call(params, request_id, agent: Principal, org_id, notes: McpNotes, not_permitted, *, complete: bool) -> Response:
    name, arguments = params.get("name"), params.get("arguments", {})
    if not isinstance(name, str) or name not in PERMISSION_OF or not isinstance(arguments, dict):
        return _rpc_error(200, request_id, -32602, "Unknown tool, or arguments that are not an object.")
    permission = PERMISSION_OF[name]
    if permission not in agent.permissions:
        return not_permitted(permission)
    if name == "list_notes":
        if arguments:
            return _tool_error(request_id, "list_notes takes no arguments.", complete)
        found = {"notes": await run_in_threadpool(notes.list_notes, org_id)}
    else:
        text = arguments.get("text")
        if set(arguments) != {"text"} or not notes.valid_text(text):
            return _tool_error(request_id, "Give a text of 1 to 1000 characters.", complete)
        found = {"note": await run_in_threadpool(notes.add_note, org_id, agent.sub, text)}
    result = {"content": [{"type": "text", "text": json.dumps(found)}], "structuredContent": found, "isError": False}
    return _result(request_id, {"resultType": "complete", **result} if complete else result)


def _tool_error(request_id, text: str, complete: bool) -> Response:
    result = {"content": [{"type": "text", "text": text}], "isError": True}
    return _result(request_id, {"resultType": "complete", **result} if complete else result)


def _decoded(value: str | None) -> str | None:
    """Mcp-Name as sent, or decoded from the `=?base64?...?=` form a name outside ASCII travels in; None when it cannot be."""
    if value is None or not (value.startswith("=?base64?") and value.endswith("?=")):
        return value
    try:
        return base64.b64decode(value[len("=?base64?"):-2], validate=True).decode("utf-8")
    except (binascii.Error, UnicodeDecodeError):
        return None


def _id_of(message: object):
    value = message.get("id") if isinstance(message, dict) else None
    return value if isinstance(value, (str, int)) and not isinstance(value, bool) else None


def _result(request_id, result: dict) -> JSONResponse:
    return JSONResponse({"jsonrpc": "2.0", "id": request_id, "result": result}, headers={"Cache-Control": "no-store"})


def _rpc_error(status: int, request_id, code: int, text: str, data: dict | None = None, headers: dict | None = None) -> JSONResponse:
    error = {"code": code, "message": text}
    if data is not None:
        error["data"] = data
    return JSONResponse(
        {"jsonrpc": "2.0", "id": request_id, "error": error}, status_code=status, headers={"Cache-Control": "no-store", **(headers or {})}
    )


def _version_error(request_id, requested: str) -> JSONResponse:
    return _rpc_error(
        400, request_id, -32022, "Unsupported protocol version.", data={"supported": [CURRENT, *OLDER], "requested": requested}
    )


class _McpOrigins:
    """The Origin rule of MCP (against DNS rebinding) and CORS, on the two MCP paths only.

    On /mcp, a request with an Origin that is not exactly one of the allowed ones is a 403 before anything else, the token included. A
    request without Origin is a program's, not a browser's, and passes. An allowed origin gets its own value back, the exposed
    WWW-Authenticate and `Vary: Origin`, and never `Access-Control-Allow-Credentials`: the token is a header, never a cookie. On the
    metadata path a foreign origin is not refused (the document is public) and gets no CORS header.
    """

    def __init__(self, app: ASGIApp, *, mcp_path: str, metadata_path: str, origins: tuple[str, ...]) -> None:
        self.app = app
        self.methods = {mcp_path: "POST, OPTIONS", metadata_path: "GET, OPTIONS"}
        self.mcp_path = mcp_path
        self.origins = frozenset(origins)

    async def __call__(self, scope: Scope, receive: Receive, send: Send) -> None:
        if scope["type"] != "http" or scope["path"] not in self.methods:
            await self.app(scope, receive, send)
            return
        sent = [value.decode("latin-1") for name, value in scope["headers"] if name == b"origin"]
        if not sent:
            await self.app(scope, receive, send)
            return
        origin = sent[0]
        if len(sent) != 1 or origin not in self.origins:
            if scope["path"] == self.mcp_path:
                log.debug("an MCP request from an origin that is not allowed")
                answer = JSONResponse({"error": "forbidden_origin"}, status_code=403, headers={"Cache-Control": "no-store"})
                await answer(scope, receive, send)
            else:
                await self.app(scope, receive, send)
            return
        if scope["method"] == "OPTIONS":
            preflight = Response(
                status_code=204,
                headers={
                    "Access-Control-Allow-Origin": origin,
                    "Access-Control-Allow-Methods": self.methods[scope["path"]],
                    "Access-Control-Allow-Headers": ALLOWED_HEADERS,
                    "Access-Control-Max-Age": "600",
                    "Vary": "Origin",
                    "Cache-Control": "no-store",
                },
            )
            await preflight(scope, receive, send)
            return
        cors = [
            (b"access-control-allow-origin", origin.encode("latin-1")),
            (b"access-control-expose-headers", b"WWW-Authenticate"),
            (b"vary", b"Origin"),
        ]

        async def with_cors(message):
            if message["type"] == "http.response.start":
                message = {**message, "headers": [*message.get("headers", []), *cors]}
            await send(message)

        await self.app(scope, receive, with_cors)
