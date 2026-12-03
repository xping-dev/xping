---
spec: "078"
status: on-hold
depends_on: ["007", "023", "034", "038", "039", "044", "046"]
---

# Spec 078: MCP Server

> **On hold (2026-12-03): optional, don't build yet.** §3's verdict is not to build it until its gates are met: about 10 active teams (G0), two teams asking for a named client (G1), and Spec 067 H1 not refuted (G2) (PR #140). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §9 "MCP later if at all"; Q6). This file fixes whether it is worth building (§3), the gates (§4), and, if built, the command, transport, tool and protocol surface. Optional and size S: built only after about 10 active teams and when its own gate (§4) holds. **Recommendation: don't build it yet** (§3).
> Contract: the command `xping mcp` (§5), a Model Context Protocol server over **stdio only** (§6); one tool, `check`, that runs Spec 039's `check --local --agent` and returns Spec 007's check result (§7); the server's `instructions`, rendered from Spec 044's skill (§8). Code: `Xping.Cli/Mcp`, a small JSON-RPC loop on `System.Text.Json`, no SDK (§9, O1).
> No new diagnostic, exit code, config key, option of another command, or public schema. No new package (O1 is the alternative). The tool's output is the check result byte for byte; the tool's name and arguments are documented in `docs/reference/` (Spec 046) as an agent contract, versioned with the CLI.

## 1. Summary

Agents already reach Xping without MCP: the skill (Spec 044) tells them to run `xping check --local --agent --format json` (Spec 039) and how to read the versioned JSON (Spec 007, Spec 034). Q6 put all AI in the customer's agents, fed by that JSON. MCP is a second door to the same room.

If built:

- `xping mcp` is a local process the agent's client starts. It speaks MCP over stdin and stdout and nothing else: **no network listener, no HTTP transport** (§6).
- It offers **one tool**, `check`, which is `check --local --agent --format json` in process. The tool result is the same JSON document the CLI prints, as `structuredContent` and as text (§7).
- It sends the skill's text as the server's `instructions`, so an MCP client that never loads the skill still gets the rules and how to read the result (§8).
- It runs no test command, writes no file, calls no model (no MCP sampling), and fetches nothing (§10).

Rules of thumb: **MCP is a wrapper, never a second engine.** Everything the tool returns, the CLI returns for the same inputs. **stdio or nothing.** **Agent policy always**: an MCP caller can't pick the laxer human policy.

## 2. Conventions

As Spec 039 §2. Also:

| Term | Meaning |
|---|---|
| MCP | The Model Context Protocol: JSON-RPC 2.0 messages between a client (the agent's host: Claude Code, Copilot, Cursor, VS Code) and a server. |
| Client | The process that starts `xping mcp` and talks to it. Xping never acts as a client. |
| stdio transport | MCP's local transport: the client starts the server as a child process; each message is one line of UTF-8 JSON on stdin or stdout; stderr is a log. |
| Protocol version | MCP's dated version string (`2025-11-25`, `2026-07-28`), agreed in `initialize`. |

## 3. Does MCP add anything?

Honestly: **little, for the agents Xping targets today.** The verdict comes first because it decides whether this spec is built at all.

| | Skill + CLI (Spec 044) | MCP server |
|---|---|---|
| Agents with a shell (Claude Code, Copilot coding agent and CLI, Cursor agent, Codex) | Works. These are Spec 044's targets and Spec 067's agents. | Works, but adds a config file per client, a long-running process and a second contract to keep in step. |
| Agents without a shell, or with shell denied by policy (some IDE chat modes, locked-down enterprise setups that allow MCP servers but not commands) | Can't run Xping. | Can run `check`, but **can't run the tests**: no `xping capture`, so results are missing or stale (XPD054) and XP005 sees nothing. Diff rules still work. |
| Getting the command line right | The skill spells it out; a wrong one is exit 64 and no JSON. | A typed tool: arguments checked by schema, no command line. |
| Being found | Skills load when their description matches (Spec 044 Risks: "agents may not load the skill"). | Tools are listed in every session the server runs in; `instructions` arrive at connection. |
| Output | Spec 007 JSON on stdout. | The same JSON. |

So MCP helps in two narrow cases: agents that may not run commands, and agents that don't load the skill. The first gets a weaker check (no fresh test results). The second is better fixed in the skill's description, which Spec 067's transcripts will show. Neither is a reason to build before someone asks.

Costs if built: one more surface to version with the check result (the tool's name and arguments); a protocol that changes yearly (§9); a process that lives for a whole agent session; one more config snippet per client in the docs. All small (size S), but not free.

**Recommendation:** keep on hold until G1 (§4) holds. If built, keep it to §5–§10: one tool, stdio, no capture.

## 4. Gates

| Gate | Condition | Why |
|---|---|---|
| G0 | About 10 teams run the free CLI actively (pre-spec §12 item 8, roadmap M6). No telemetry: teams say so. | All of section 7 waits for it. |
| G1 | At least two teams ask for MCP, each naming a client and why the skill doesn't serve it (no shell, or the skill not loading). | §3: MCP's value is real only where the skill fails. |
| G2 | If Spec 067 has run: H1 (Xping helps beyond AGENTS.md rules) is not refuted. If it hasn't run, G1 alone. | A second door to a tool that doesn't change agent behaviour adds nothing. |

## 5. Command

```
xping mcp [--verbose]
```

- Starts the server on stdin and stdout (§6) and runs until stdin closes. On end of input the running call is cancelled (no response), queued calls are dropped without responses, and the exit is 0, as for SIGTERM (§5.1).
- No `--port`, `--host`, `--http` or `--transport`: there is one transport (§6).
- The repository is the **current directory at startup**, as for every other command. Each `check` call finds the repository from it again (`git rev-parse --show-toplevel`, Spec 039), so a server started outside a repository still starts, and each call returns Spec 039's XPD017 result. Client-sent MCP `roots` are not read (O3).
- `--verbose` writes Spec 039's verbose lines to stderr for each call.
- Not interactive. Never prompts. Reads no environment variable that other commands don't read.

Clients start it from their config, for example Claude Code's `.mcp.json`:

```json
{ "mcpServers": { "xping": { "command": "xping", "args": ["mcp"] } } }
```

Neither `init` (Spec 043) nor `skills install` (Spec 044) writes such a file (O2): an MCP server in a repository's config is started by every clone's agent, and each client asks its user to trust it. The docs page (§12) gives the snippet per client.

### 5.1 Exit codes

| Code | When |
|---|---|
| 0 | stdin closed (the client stopped the server). |
| 64 | A parse error. |
| 70 | An unexpected exception in the protocol loop, outside a call (XPD018 to stderr). An exception inside a call is contained as Spec 039 §8 says and returned as a result (§7.3). |
| 130 | Interrupted with Ctrl+C (SIGINT), the code's existing meaning. SIGTERM, which clients send to stop a stdio server, is a normal stop: the running call is cancelled and the exit is 0, as for stdin closed. |

No new code. A `block` finding is never the process's exit code: the server answers many calls, and each result carries its own `exitCode`.

## 6. Transport

**stdio only.** The client starts `xping mcp` as its own child; messages are newline-delimited JSON-RPC 2.0 on stdin and stdout, UTF-8, no BOM, as the MCP stdio transport defines. Batches are not used (MCP dropped them in `2025-06-18`).

- **stdout holds only protocol messages.** Nothing else in the process may write to it: each call gets its own `CliContext` whose output stream is a buffer and whose output writer is `TextWriter.Null` (§9), and `Console.Out` is redirected to stderr at startup so a stray write can't corrupt the channel. `NothingButJsonRpcOnStdout` (§13) checks every line.
- **stderr is a log.** Diagnostics go there in Spec 005 §8's format, as for every command (Spec 034 §3), and `--verbose` lines. Clients show stderr in their logs; none of it is protocol.
- **No HTTP transport, rejected.** MCP's Streamable HTTP transport opens a listening socket. Even bound to `127.0.0.1` it lets any local process, and through DNS rebinding a web page, call `check` and read repository facts (test names, paths, history); it needs session handling, origin checks and auth to be safe. AGENTS.md allows no outbound calls; a listener is inbound, but it is how data leaves through someone else's request. stdio has none of this: only the process that started the server can talk to it. A remote agent that needs Xping runs it where the code is, over its own shell or its own local MCP client.
- Logging over MCP (`notifications/message`), `resources`, `prompts`, `completions`, `roots`, `sampling` and `elicitation` are not offered or used (§10).

## 7. The `check` tool

### 7.1 Descriptor (`tools/list`)

```json
{
  "name": "check",
  "title": "Xping check",
  "description": "Checks that tests weren't weakened (assertions removed or loosened, timeouts raised, tests skipped, the class under test mocked, fingerprints changed) and explains failing tests with their history. Use it when you change, fix, add or delete tests, when tests fail, and before you finish a task that touched tests or the code they cover. Same as `xping check --local --agent --format json`; returns the Xping check result: read `outcome`, `findings` and `diagnostics`.",
  "inputSchema": {
    "type": "object",
    "properties": {
      "base": { "type": "string", "minLength": 1, "maxLength": 256, "description": "Only when a diagnostic XPD024 says origin/HEAD is not set: origin/<default branch>. Same as --base." },
      "results": { "type": "array", "maxItems": 64, "items": { "type": "string", "minLength": 1, "maxLength": 1024 }, "description": "Test result file patterns, relative to the directory the server started in (normally the repository root). Same as --results. Leave out to use the latest local test run." }
    },
    "additionalProperties": false
  },
  "outputSchema": { "$comment": "schema/check-result.schema.json (Spec 007), inlined at build time" },
  "annotations": { "readOnlyHint": true, "idempotentHint": true, "openWorldHint": false }
}
```

- The `description` is Spec 044 §5.1's skill description, word for word, then one sentence naming the CLI command and the result. Built from the same string, so the two can't drift; a test checks it (§13).
- `outputSchema` is the check-result schema of the CLI's major (Spec 007), an embedded resource, inlined with `$id` dropped and local `$ref`s kept. Its root is an object, as MCP requires. MCP's default dialect is JSON Schema 2020-12, the schema's own; the recorded client replays (§13) check that each Spec 044 client lists and calls the tool with it.
- No `agent` argument: the call is always an agent run (§7.2). No `format` or `output`: the result is the JSON, and the tool writes no file.
- `readOnlyHint` holds: local mode writes nothing (Spec 039 §5), and the tool has no `--output`.

### 7.2 Call (`tools/call`)

The arguments become Spec 039's `CheckOptions` with `Local: true`, `Agent: true`, `Format: Json`, no `Output`. Authorship is `agent` with Spec 039's one signal, kind `agentFlag`, text `Marked as agent-authored by the caller.`: an MCP client is an agent, and letting it choose the human policy would let it pick the laxer one (Q18).

Arguments are checked before anything runs, as a parse error is exit 64 on the CLI. Each failure is a tool result with `isError: true` and one text item naming the argument and the rule it broke (``Argument `results[1]`: the pattern leaves the repository.``), so the model sees it and can correct the call, as MCP says for input validation errors. No check runs. A JSON-RPC error `-32602` is kept for a malformed `tools/call` itself: an unknown tool name, or `arguments` that is present and not an object. A missing or `null` `arguments` is `{}`, the usual call.

- Unknown argument, wrong type, or a length or count limit of §7.1.
- `base` starting with `-`, or holding a control character.
- A `results` pattern that fails Spec 023 §4's `ResultPatternSyntax.Validate` (the CLI's XPD009 and exit 64), or is absolute.

The CLI's `--results` takes any path because the person typing it owns the machine; an MCP caller is a model that may be acting on injected text, so the tool reads result files only inside the repository. A lexical check (no `..`) would both block a server started in a subdirectory from reaching `../TestResults` and miss a tracked symlink (`results/x.trx -> ~/.ssh/…`), so containment is enforced where files are opened instead: the tool sets `CheckOptions.ContainResults`, and Spec 023's reader applies it to **every file reached from a `results` pattern** (a literal file, a glob match, a file found by walking a directory or a sessions folder the pattern names). The reader opens the file, then checks the handle's final path (symlinks resolved by the OS, so nothing can be swapped between check and use) against the repository root the pipeline resolved, compared by real path; outside it, the handle is closed before a byte is read. A refused file is reported as Spec 023 §4.3 reports an unreadable one from the same source, with the reason `outside the repository`: a literal file is XPD002 (error), a glob or walk match is skipped with XPD041 (warning), so one stray link in a folder doesn't fail the check. The default local store, found without a pattern (Spec 039 §4.4, Spec 022 §6), is not contained: `XPING_LOCAL_STORE` and the SDK's profile fallback put it outside the repository on purpose, and the caller can't point it anywhere. The CLI leaves `ContainResults` false and is unchanged. Patterns are relative to the startup directory, as `--results` is to the current directory (Spec 023 §4), so the same pattern reads the same files through both.

Calls run one at a time, in the order received; a second call waits in a queue. `check --local` reads git and files only, so serialising costs little and keeps `CliContext` and git simple.

### 7.3 Result

```json
{
  "content": [ { "type": "text", "text": "<the check result JSON>" } ],
  "structuredContent": { "...": "the check result" },
  "isError": false
}
```

- **The text is the bytes** `xping check --local --agent --format json` writes to stdout for the same repository and arguments, decoded as UTF-8, except `timing`, which is per call (§9) and is what `CheckResultJson.ForComparison` drops. `structuredContent` is the same document parsed, written compactly inside the response line; the original bytes, newlines included, travel only as the escaped `content[0].text` string, since a stdio message may hold no raw newline. Clients that read only `content` get everything (MCP asks servers with an `outputSchema` to send both).
- **Every check result is a tool success**, `isError: false`, whatever its `outcome`: `block` (exit 1 on the CLI) and `error` (exit 2 or 70, Spec 039 §8) are answers the agent reads, as the skill says (Spec 044 §7.1). Setting `isError` for them would make some clients drop `structuredContent` or show the result as a failed call.
- A check that produced **no result** (Spec 038 §6.2's reporter row: the JSON writer itself failed) is `isError: true` with one text item, the XPD018 line. That and §7.2's argument failures are the only `isError: true` results.
- **No truncation.** The result is what the CLI writes, and it has no size bound: Spec 007's writer caps nothing (only its reader, §9 there, does). It grows with the change's findings and is sent twice (text and `structuredContent`). Clients cap tool output; a result over a client's cap is cut by the client, not by Xping, and the docs (§12) say how to raise the cap where the client allows it. Through the CLI the same result has the same size, so an agent reading stdout meets the same limit.

### 7.4 Cancellation and progress

- `notifications/cancelled` for a running call cancels its token. The call ends as Spec 038's cancellation does (no result), and the server sends no response, as MCP says for cancelled requests.
- A cancelled call still in the queue (§7.2) is removed and never runs; no response.
- No progress notifications: Spec 038 §7's budget is 30 s, and stage names in progress messages would be one more thing to keep stable.

## 8. Instructions

`initialize`'s result carries `instructions`: Spec 044's rendered skill body (§7.1 there, the same `skill.md`, the same `{{agentsRules}}` and `{{jsonMajor}}`), preceded by one paragraph:

> In this session `xping check --local --agent`, with or without `--format json`, is the `check` tool of this server, and its `base` argument is `--base`. The tool returns the JSON described below as its result; the lines about stdout, stderr and exit 64 apply to the command line only. Every other command in this text (`xping capture`, `xping fingerprint add`, `xping skills install`, `git remote set-head`, `git fetch`) needs a shell. If you can't run commands: for XPD024 pass `base` as described, and for anything else say in your report what you couldn't run.

So the rules, the field table and "What to do" are the skill's, byte for byte; a change to the skill changes the instructions in the same PR (Spec 044 §8). `TheInstructionsAreTheSkill` (§13) checks it.

`serverInfo` is `{ "name": "xping", "version": <the CLI's informational version> }`. Capabilities: `{ "tools": { "listChanged": false } }` and nothing else.

## 9. Protocol and code (`Xping.Cli/Mcp`)

**No SDK.** The server needs `initialize`, `notifications/initialized`, `ping`, `tools/list`, `tools/call` and `notifications/cancelled`, on one transport. That is a small JSON-RPC loop on `System.Text.Json`, which every project already uses. The official C# SDK (`ModelContextProtocol.Core`, 1.0 in March 2026, 2.0 in July 2026 for protocol `2026-07-28`) would add a package with its own transitive dependencies, HTTP client transports Xping must never use (AGENTS.md hard rule), and a major version every few months to follow; for six methods it isn't worth it (O1).

- **Versions.** `McpProtocol.Supported` lists the protocol versions the server speaks, newest first. Phase 1 starts with the newest version the Spec 044 clients (Claude Code, Copilot, Cursor) negotiate when it is built, plus the one before. On `initialize`, a requested version in the list is echoed; any other gets the newest, as the MCP lifecycle says, and the client decides.
- **Requests before `initialize`**, other than `ping`, get `-32600`. Unknown methods get `-32601`; unknown notifications are ignored. A line that isn't JSON gets `-32700` with a null id. A line over 1 MiB is answered `-32600` and skipped, so a broken client can't make the server buffer without limit.
- **Responses** are written whole, one line each, through one writer, so two never interleave.

```csharp
// Xping.Cli/Mcp
internal sealed class McpCommand;                     // `xping mcp`, §5
internal sealed class McpServer                       // the loop, §6, §9
{
    public Task<int> RunAsync(Stream input, Stream output, CancellationToken cancellationToken);
}
internal static class McpProtocol                     // versions, error codes, message shapes
{
    public static IReadOnlyList<string> Supported { get; }
}
internal sealed class CheckTool                       // §7: descriptor, argument checks, the call
{
    public Task<CheckToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken);
}
internal sealed record CheckToolResult(byte[]? Json, string? ErrorText);  // Json: §7.3; ErrorText: an argument failure (§7.2) or the no-result XPD018 line (§7.3), sent with isError
internal static class McpInstructions                 // §8: the paragraph plus SkillText's body
{
    public static string Render(int jsonMajor);
}
```

- `CheckTool` builds a fresh `CliContext` per call over a `ConsoleIO` whose `OutputStream` is a `MemoryStream` (Spec 034 §3 gives `ConsoleIO` a stream beside its writers), with `TextWriter.Null` as its output writer and the process's stderr as its error writer. The JSON reporter writes into the buffer through Spec 034's `StandardOutputDestination`; the buffer is the tool result.
- **Timing per call.** Spec 038 §4.1 dates `timing.startedAt` from the process start and measures `startup` from there, which in a server that lives for a whole session would grow with its uptime. `CheckPipeline.RunAsync` gains an optional `DateTimeOffset? startedAt`: the CLI passes nothing (process start, as now); `CheckTool` checks arguments on receipt (§7.2) and passes the time the call leaves the queue, so `startup` covers that call's context set-up only. `TheTimingIsPerCall` (§13) checks it.
- **Containment.** `CheckOptions` gains `bool ContainResults`; the pipeline passes the repository root it resolved (real path) to Spec 023's `ResultReadOptions.ContainRoot` (§7.2). The CLI leaves it false. With `startedAt`, the only changes outside `Xping.Cli/Mcp`.
- **stdin is the protocol too.** Each call's `ConsoleIO.Input` is `TextReader.Null`, and `GitRunner` gives every child process an empty stdin (redirected and closed), so neither git nor a filter or hook it runs can consume a client message.
- `McpInstructions` uses Spec 044's `SkillText` for the body.
- Module rule: all in `Xping.Cli`; nothing references it (AGENTS.md). No new project, no new package.

## 10. Hard rules

| Rule | How this spec keeps it |
|---|---|
| No data leaves the customer environment | stdio only, no listener (§6). The tool runs `check --local`, which makes no network call (Spec 039 §5). No HTTP client is created; `McpMakesNoNetworkCall` (§13). |
| Deterministic | Same inputs, same bytes as the CLI except the per-call `timing` (§7.3); `TheToolResultIsTheCliOutput`. No clock, randomness or ordering beyond the CLI's. |
| No LLM calls | The server never sends `sampling/createMessage`, which would ask the client's model to generate text: an LLM call by proxy. Not declared, not used, and `TheServerSendsNoRequests` checks that the server only ever answers. |
| No SDK dependency | No `Xping.Sdk.*` reference; no MCP SDK either (§9). |
| Not Native AOT, not trimmed | Unchanged; the server is part of the same executable. |

The server also never starts a process other than `git` (through `GitRunner`, as `check --local`): no `capture` tool (§11), no shell.

## 11. Out of scope

- **A `capture` tool.** It would run a command the model names, which is a shell by another name. An agent with a shell runs `xping capture` itself; one without a shell shouldn't get one from Xping. The cost is §3's: no fresh results for shell-less agents.
- **A `fingerprint add` tool.** It writes source files. Agents that edit files can run the CLI; recommended later only if G1's teams ask (O4).
- **Resources** (the latest result, rule pages) and **prompts**. The tool and `instructions` cover what an agent needs; rule pages are Spec 046's, on the web.
- **CI.** `check` without `--local`, `record`, `compact` stay CI commands.
- **Writing MCP client config** from `init` or `skills install` (O2).
- **Spec 067** gets no MCP condition. It measures whether Xping's evidence changes agent behaviour; MCP changes only how the evidence is delivered, and a fifth condition would add a quarter to the 576 runs (144 more, O5).

## 12. Docs (Spec 046)

`docs/reference/mcp.md`: what the server is for (§3's two cases, said plainly), the stdio-only rule, the tool's arguments and result, and the config snippet for each Spec 044 client. The command reference gets `xping mcp` from code, as every command.

## 13. Tests

**`Xping.Cli.Tests/Mcp`**

- Protocol: `InitializeEchoesASupportedVersion` / `AnUnsupportedVersionGetsTheNewest` / `RequestsBeforeInitializeAreRejected` / `PingWorksBeforeInitialize` / `AnUnknownMethodIsMethodNotFound` / `AnUnknownNotificationIsIgnored` / `ALineThatIsNotJsonIsAParseError` / `AnOversizedLineIsRejectedAndSkipped` / `ResponsesNeverInterleave`
- Tool: `ToolsListHasOnlyCheck` / `TheDescriptionIsTheSkillDescriptionPlusOneSentence` / `TheOutputSchemaIsTheCheckResultSchema` / `AnUnknownToolIsInvalidParams` / `AnUnknownArgumentIsAToolError` / `ABaseStartingWithADashIsAToolError` / `AnInvalidPatternIsAToolError` / `AnAbsolutePatternIsAToolError` /  `PatternsAreRelativeToTheStartupDirectory` / `CallsRunOneAtATime` / `ACancelledCallGetsNoResponse` / `ACancelledQueuedCallNeverRuns`
- `TheInstructionsAreTheSkill` (the rendered instructions are §8's paragraph followed by `SkillText`'s body, byte for byte) / `TheServerDeclaresOnlyTools` / `TheServerSendsNoRequests`
- Fixtures: sessions recorded from each Spec 044 client in `samples/mcp/` (handshake, `tools/list`, a `tools/call`), replayed through `McpServer` (`EachRecordedClientCompletesASession`).
- `AMissingArgumentsObjectIsAnEmptyCall`

**`Xping.Cli.IntegrationTests/Mcp`** (`TempGitRepo`, server on in-memory streams)

- `TheToolResultIsTheCliOutput` (for Spec 039's end-to-end repositories: `block`, `warn`, `pass`, XPD024 and XPD055 cases; `content[0].text` equals `xping check --local --agent --format json` stdout after `CheckResultJson.ForComparison`, and `structuredContent` equals it parsed)
- `TheTimingIsPerCall` (a second call an hour of fake time after the first has `startedAt` at its own start and a `startup` under Spec 038's 1 s target)
- `TheCallIsAlwaysAnAgentRun` (`policy.applied: agent`, one `agentFlag` signal)
- `AnErrorOutcomeIsNotAToolError` / `OutsideARepositoryEachCallIsXPD017`
- `NothingButJsonRpcOnStdout` (every stdout line parses as a JSON-RPC message, across a session with a `block` call, an `error` call and `--verbose`)
- `TheToolWritesNoFile` (the working tree and `.git` are unchanged after calls)
- `McpMakesNoNetworkCall` (a container double: no `HttpClient` resolved, as Spec 044's `InstallCallsNoNetwork`)
- `ALiteralSymlinkOutsideIsXPD002` (`outcome: error`, no byte of the target read) / `AGlobbedSymlinkOutsideIsSkippedWithXPD041` / `ASessionsFolderSymlinkedOutsideIsNotRead` / `DotDotInsideTheRepositoryWorks` (server started in a subdirectory, `../TestResults/*.trx`) / `TheDefaultStoreOutsideTheRepositoryIsRead` (`XPING_LOCAL_STORE` outside, no `results`: as the CLI)
- `GitGetsNoStdin` (a session where a call runs while the client sends the next request: the request is answered)
- `StdinClosedIsExit0` (with a call running and one queued: no response to either, exit 0)

**Process level** (`Xping.Cli.IntegrationTests/Mcp`, the built executable as a child process): `SigtermIsExit0`.

## 14. Decisions

| Question | Decision |
|---|---|
| Build it? | Not until G1 (§3, §4). If built, as small as here. |
| Transport | stdio only. Streamable HTTP rejected: a listener, auth and origin checks for no local benefit (§6). |
| Tools | One, `check`. No `capture` (a shell by proxy), no `fingerprint add` yet (§11). |
| Agent or human policy | Always agent; not an argument (§7.2). |
| Output | The CLI's JSON, byte for byte, as `structuredContent` and text (§7.3). |
| `block` and `error` outcomes | Tool successes; the agent reads `outcome` (§7.3). |
| Where the reading guidance lives | The skill's text, sent as `instructions` (§8). One source. |
| `results` paths | Relative to the startup directory, as the CLI's; every file reached from them is read only if its real path is inside the repository, checked on the open handle, unlike the CLI (§7.2). The default store isn't contained. |
| Bad arguments | Tool results with `isError: true`, so the model sees them; `-32602` only for an unknown tool or a malformed call (§7.2). |
| MCP SDK | None; a hand-written loop on `System.Text.Json` (§9, O1). |
| Repository | The startup directory; MCP `roots` ignored (§5, O3). |
| New exit code or diagnostic | None. |

## 15. Open points

Business (the user decides):

- **B1. Build it at all?** Recommended: no, until G1. §3 finds two narrow cases; the skill plus `--format json` serves every agent Xping targets today. Alternative: build it now as a cheap S-sized signal that Xping is "agent-ready", accepting the upkeep.

Technical:

- **O1. SDK or hand-written loop.** Recommended: hand-written (§9): six methods, no new package, no HTTP code in the binary. Alternative: `ModelContextProtocol.Core`, which tracks new protocol versions for us; then the PR names its transitive packages and its license, and a test asserts no HTTP transport type is constructed.
- **O2. Writing client config.** Should `skills install --target claude` also add `xping` to `.mcp.json`? Recommended: no; the docs give snippets (§5, §12). A server in a committed config starts in every clone, and clients ask each user to trust it.
- **O3. `roots`.** Some clients may start servers outside the workspace. Recommended: rely on the startup directory, which each client's config can set; read `roots` only if a G1 client needs it.
- **O4. A `fingerprint add` tool.** Recommended: only if G1's teams ask for it with a shell-less client (§11).
- **O5. MCP as a Spec 067 condition.** Recommended: no (§11). If G1 is met, a small follow-up with the skill versus MCP delivery, rules held constant, is the cheaper question.

## 16. Changes to other specs

Now (this PR):

- **Work breakdown §7:** the row becomes an entry with this file's link, scope, gates and open points.

When built, in the PR that changes the behaviour (AGENTS.md):

- **Spec 044**: `SkillText` exposes the rendered body for `McpInstructions` (§8), and §8 there notes that the skill text is also the MCP instructions.
- **Spec 038** §4.1 and §9: `CheckPipeline.RunAsync`'s optional `startedAt`, `CheckOptions.ContainResults` (§9).
- **Spec 023** §4.3, §7 and its C# API: `ResultReadOptions.ContainRoot`, and the `outside the repository` reason for XPD002 and XPD041 (§7.2); `docs/reference/diagnostics.md` to match.
- **Spec 011** (`GitRunner`): children get an empty stdin (§9).
- **Spec 046**: `docs/reference/mcp.md` and `xping mcp` in the command reference (§12).
- **Spec 039** §13 "Out of scope": the MCP line points to this spec as built.

## 17. Implementation phases

One phase on `feat/spec-078-mcp-server` off `main` (AGENTS.md, Workflow). It starts when G0, G1 and G2 (§4) hold and Specs 039 and 044 are in `main`.

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Server | `1-mcp-server` | §5–§12 and §16's "when built" changes | All of §13 | — (G0–G2 met, B1 decided; Specs 039 and 044 in `main`) |

Write `TheToolResultIsTheCliOutput` first: it is the property that keeps MCP a wrapper.

## 18. Acceptance criteria

- Every test of §13 passes.
- `xping mcp` speaks MCP over stdio only; no listening socket or HTTP client exists in the process.
- For each of Spec 039's end-to-end repositories, the `check` tool's result equals `xping check --local --agent --format json` after `CheckResultJson.ForComparison`.
- The server's `instructions` are §8's paragraph plus Spec 044's skill body, byte for byte.
- Argument failures are `isError: true` results naming the argument; no byte of a file reached from a `results` pattern whose real path is outside the repository is read.
- No new exit code, diagnostic, config key or package; `ExitCodes.cs`, `DiagnosticCodes` and their docs are unchanged.
- §16's "when built" changes to other specs are made.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
