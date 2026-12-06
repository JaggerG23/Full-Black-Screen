#!/usr/bin/env python3
"""
Verification suite for MonitorBlackout (strict C# 5.0 / Win32 / WinForms).
Uses Python 3 standard library only.
"""

from __future__ import annotations

import datetime
import os
import re
import struct
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from typing import Dict, List, Optional, Tuple


SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
PROJECT_ROOT = os.path.dirname(SCRIPT_DIR)
SRC_DIR = os.path.join(PROJECT_ROOT, "src")


# ---------------------------------------------------------------------------
# C# Tokenizer & Strict C# 5.0 Linter
# ---------------------------------------------------------------------------

@dataclass
class Token:
    kind: str  # IDENT, KEYWORD, NUMBER, STRING, CHAR, OP, PUNCT, INTERP_STRING
    value: str
    line: int
    col: int


CSHARP_KEYWORDS = {
    "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char",
    "checked", "class", "const", "continue", "decimal", "default", "delegate",
    "do", "double", "else", "enum", "event", "explicit", "extern", "false",
    "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit",
    "in", "int", "interface", "internal", "is", "lock", "long", "namespace",
    "new", "null", "object", "operator", "out", "override", "params", "private",
    "protected", "public", "readonly", "ref", "return", "sbyte", "sealed",
    "short", "sizeof", "stackalloc", "static", "string", "struct", "switch",
    "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
    "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    # contextual keywords relevant to C# 5/6/7/8
    "var", "get", "set", "add", "remove", "where", "async", "await", "yield",
    "partial", "value", "nameof", "not", "and", "or",
}

CS_TYPE_KEYWORDS = {
    "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int",
    "uint", "long", "ulong", "object", "short", "ushort", "string", "var",
}


def tokenize_csharp(source: str) -> Tuple[List[Token], List[str]]:
    """
    Tokenize C# source accurately, stripping comments and tracking exact line/col.
    Flags interpolated strings ($"...", $@"...", @$"...") and digit separators (1_000).
    """
    tokens: List[Token] = []
    errors: List[str] = []
    n = len(source)
    i = 0
    line = 1
    col = 1

    def advance(count: int = 1) -> None:
        nonlocal i, line, col
        for _ in range(count):
            if i >= n:
                return
            ch = source[i]
            if ch == "\n":
                line += 1
                col = 1
            else:
                col += 1
            i += 1

    def read_regular_string(start_line: int, start_col: int) -> str:
        buf = ['"']
        advance(1)  # consume opening "
        while i < n:
            ch = source[i]
            if ch == "\\":
                buf.append(ch)
                advance(1)
                if i < n:
                    buf.append(source[i])
                    advance(1)
                continue
            if ch == '"':
                buf.append(ch)
                advance(1)
                return "".join(buf)
            if ch == "\n":
                errors.append(f"Line {start_line}:{start_col}: Unterminated string literal")
                return "".join(buf)
            buf.append(ch)
            advance(1)
        errors.append(f"Line {start_line}:{start_col}: Unterminated string literal at EOF")
        return "".join(buf)

    def read_verbatim_string(start_line: int, start_col: int) -> str:
        buf = ['@"']
        advance(2)  # consume @"
        while i < n:
            ch = source[i]
            if ch == '"':
                if i + 1 < n and source[i + 1] == '"':
                    buf.append('""')
                    advance(2)
                    continue
                buf.append('"')
                advance(1)
                return "".join(buf)
            buf.append(ch)
            advance(1)
        errors.append(f"Line {start_line}:{start_col}: Unterminated verbatim string literal")
        return "".join(buf)

    while i < n:
        ch = source[i]

        # Whitespace
        if ch in " \t\r\n\f\v":
            advance(1)
            continue

        # Single-line comment
        if ch == "/" and i + 1 < n and source[i + 1] == "/":
            while i < n and source[i] != "\n":
                advance(1)
            continue

        # Multi-line comment
        if ch == "/" and i + 1 < n and source[i + 1] == "*":
            sl, sc = line, col
            advance(2)
            closed = False
            while i < n:
                if source[i] == "*" and i + 1 < n and source[i + 1] == "/":
                    advance(2)
                    closed = True
                    break
                advance(1)
            if not closed:
                errors.append(f"Line {sl}:{sc}: Unterminated multi-line comment")
            continue

        # Preprocessor directives (#region, #pragma, #if, etc.)
        if ch == "#":
            while i < n and source[i] != "\n":
                advance(1)
            continue

        # Interpolated strings: $"...", $@"...", @$"..."
        if ch == "$" and i + 1 < n and source[i + 1] == '"':
            sl, sc = line, col
            advance(1)  # $
            val = "$" + read_regular_string(sl, sc)
            tokens.append(Token("INTERP_STRING", val, sl, sc))
            continue

        if (ch == "$" and i + 2 < n and source[i + 1] == "@" and source[i + 2] == '"') or (
            ch == "@" and i + 2 < n and source[i + 1] == "$" and source[i + 2] == '"'
        ):
            sl, sc = line, col
            prefix = source[i : i + 2]
            advance(1)  # consume first char so @" starts at i
            val = prefix[0] + read_verbatim_string(sl, sc)
            tokens.append(Token("INTERP_STRING", val, sl, sc))
            continue

        # Verbatim string @"..."
        if ch == "@" and i + 1 < n and source[i + 1] == '"':
            sl, sc = line, col
            val = read_verbatim_string(sl, sc)
            tokens.append(Token("STRING", val, sl, sc))
            continue

        # Verbatim identifier @class, @event, etc.
        if ch == "@" and i + 1 < n and (source[i + 1].isalpha() or source[i + 1] == "_"):
            sl, sc = line, col
            advance(1)
            j = i
            while j < n and (source[j].isalnum() or source[j] == "_"):
                j += 1
            ident = "@" + source[i:j]
            advance(j - i)
            tokens.append(Token("IDENT", ident, sl, sc))
            continue

        # Regular string "..."
        if ch == '"':
            sl, sc = line, col
            val = read_regular_string(sl, sc)
            tokens.append(Token("STRING", val, sl, sc))
            continue

        # Char literal '...'
        if ch == "'":
            sl, sc = line, col
            buf = ["'"]
            advance(1)
            while i < n:
                c = source[i]
                if c == "\\":
                    buf.append(c)
                    advance(1)
                    if i < n:
                        buf.append(source[i])
                        advance(1)
                    continue
                if c == "'":
                    buf.append("'")
                    advance(1)
                    break
                if c == "\n":
                    errors.append(f"Line {sl}:{sc}: Unterminated char literal")
                    break
                buf.append(c)
                advance(1)
            tokens.append(Token("CHAR", "".join(buf), sl, sc))
            continue

        # Numbers (detect digit separators 1_000 and binary literals 0b101)
        if ch.isdigit() or (ch == "." and i + 1 < n and source[i + 1].isdigit()):
            sl, sc = line, col
            j = i
            is_hex = source[j : j + 2].lower() == "0x"
            is_bin = source[j : j + 2].lower() == "0b"
            if is_hex or is_bin:
                j += 2
            while j < n:
                c = source[j]
                if is_hex:
                    if c in "0123456789abcdefABCDEF_":
                        j += 1
                        continue
                else:
                    if c.isdigit() or c == "_":
                        j += 1
                        continue
                    if c == "." and j + 1 < n and (source[j + 1].isdigit() or source[j + 1] == "_"):
                        j += 1
                        continue
                    if c in "eE":
                        j += 1
                        if j < n and source[j] in "+-":
                            j += 1
                        continue
                break
            while j < n and source[j] in "fFdDmMuUlL":
                j += 1
            num_text = source[i:j]
            advance(j - i)
            tokens.append(Token("NUMBER", num_text, sl, sc))
            continue

        # Identifiers / Keywords
        if ch.isalpha() or ch == "_":
            sl, sc = line, col
            j = i
            while j < n and (source[j].isalnum() or source[j] == "_"):
                j += 1
            word = source[i:j]
            advance(j - i)
            kind = "KEYWORD" if word in CSHARP_KEYWORDS else "IDENT"
            tokens.append(Token(kind, word, sl, sc))
            continue

        # Multi-char operators (ordered longest first)
        sl, sc = line, col
        matched_op = None
        for op in ("??=", "<<=", ">>=", "=>", "??", "?.", "==", "!=", "<=", ">=", "&&", "||", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "::", "<<", ">>"):
            if source.startswith(op, i):
                matched_op = op
                break
        if matched_op:
            advance(len(matched_op))
            tokens.append(Token("OP", matched_op, sl, sc))
            continue

        # Punctuation / single-char operator
        advance(1)
        if ch in "{}()[];,":
            tokens.append(Token("PUNCT", ch, sl, sc))
        else:
            tokens.append(Token("OP", ch, sl, sc))

    return tokens, errors


def build_paren_maps(tokens: List[Token]) -> Tuple[Dict[int, int], Dict[int, int], List[str]]:
    """Build matching index maps for (), [], {} and report unbalanced brackets."""
    match_fwd: Dict[int, int] = {}
    match_rev: Dict[int, int] = {}
    errors: List[str] = []
    stack: List[Tuple[str, int]] = []
    pairs = {"(": ")", "[": "]", "{": "}"}
    closing = {")": "(", "]": "[", "}": "{"}

    for idx, tok in enumerate(tokens):
        if tok.kind == "PUNCT":
            if tok.value in pairs:
                stack.append((tok.value, idx))
            elif tok.value in closing:
                expected_open = closing[tok.value]
                if not stack:
                    errors.append(f"Line {tok.line}:{tok.col}: Unmatched closing '{tok.value}'")
                else:
                    top_ch, top_idx = stack.pop()
                    if top_ch != expected_open:
                        top_tok = tokens[top_idx]
                        errors.append(
                            f"Line {tok.line}:{tok.col}: Mismatched '{tok.value}' for '{top_ch}' opened at line {top_tok.line}"
                        )
                    else:
                        match_fwd[top_idx] = idx
                        match_rev[idx] = top_idx

    for ch, idx in stack:
        tok = tokens[idx]
        errors.append(f"Line {tok.line}:{tok.col}: Unclosed '{ch}'")

    return match_fwd, match_rev, errors


def parse_type_end(tokens: List[Token], start: int) -> Optional[int]:
    """
    If tokens[start:] starts with a plausible C# type (e.g. int, string, Foo.Bar<T>[]?),
    return the index immediately AFTER the type; otherwise return None.
    """
    n = len(tokens)
    if start >= n:
        return None

    idx = start
    tok = tokens[idx]
    if tok.value in CS_TYPE_KEYWORDS or tok.kind == "IDENT":
        idx += 1
    else:
        return None

    # Dotted namespace/nested type: Foo.Bar.Baz
    while idx + 1 < n and tokens[idx].value == "." and tokens[idx + 1].kind == "IDENT":
        idx += 2

    # Generic arguments <...>
    if idx < n and tokens[idx].value == "<":
        depth = 1
        j = idx + 1
        while j < n and depth > 0:
            v = tokens[j].value
            if v == "<":
                depth += 1
            elif v == ">":
                depth -= 1
            elif v == ">>":
                depth -= 2
            elif v in (";", "{", "}", "(", ")"):
                return None
            j += 1
        if depth != 0:
            return None
        idx = j

    # Nullable ?
    if idx < n and tokens[idx].value == "?":
        idx += 1

    # Array rank specifiers [], [,]
    while idx < n and tokens[idx].value == "[":
        j = idx + 1
        while j < n and tokens[j].value == ",":
            j += 1
        if j < n and tokens[j].value == "]":
            idx = j + 1
        else:
            break

    return idx


def lint_csharp_5(source: str, filename: str) -> List[str]:
    """
    Validate strict C# 5.0 rules with comment/string awareness and zero false positives.
    """
    tokens, lex_errors = tokenize_csharp(source)
    issues: List[str] = [f"{filename}: {e}" for e in lex_errors]

    match_fwd, match_rev, bracket_errors = build_paren_maps(tokens)
    issues.extend(f"{filename}: {e}" for e in bracket_errors)

    n = len(tokens)

    # Track structural brace contexts: 'namespace', 'type', 'accessor', 'body'
    brace_stack: List[str] = []
    # Track whether we are currently inside a field/member initializer (= ... ;) at type scope
    in_type_initializer = False
    # Track pending brace kind triggered by recent tokens
    pending_brace_kind: Optional[str] = None

    for idx, tok in enumerate(tokens):
        prev = tokens[idx - 1] if idx > 0 else None
        nxt = tokens[idx + 1] if idx + 1 < n else None
        scope = brace_stack[-1] if brace_stack else "top"

        # 1. Interpolated strings ($"...", $@"...", @$"...")
        if tok.kind == "INTERP_STRING":
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 6+ interpolated string")

        # 2. Digit separators & binary literals (1_000, 0b101)
        if tok.kind == "NUMBER":
            if "_" in tok.value:
                issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 7+ digit separator in '{tok.value}'")
            if tok.value.lower().startswith("0b"):
                issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 7+ binary literal '{tok.value}'")

        # 3. Null-conditional ?. and ?[
        if tok.kind == "OP" and tok.value == "?.":
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 6+ null-conditional operator '?.'")
        if tok.kind == "OP" and tok.value == "?" and nxt and nxt.value == "[":
            # Allow nullable value-type array declarations (int?[]) and creations (new int?[2])
            close_idx = match_fwd.get(idx + 1)
            is_empty_rank = False
            if close_idx is not None:
                inner = tokens[idx + 2 : close_idx]
                if all(t.value == "," for t in inner):
                    is_empty_rank = True
            is_new_nullable_array = False
            if prev and (prev.value in CS_TYPE_KEYWORDS or prev.kind == "IDENT"):
                k = idx - 1
                while k >= 2 and tokens[k - 1].value == ".":
                    k -= 2
                if k > 0 and tokens[k - 1].value == "new":
                    is_new_nullable_array = True
            if not is_empty_rank and not is_new_nullable_array:
                issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 6+ null-conditional element access '?['")

        # 4. Null-coalescing assignment ??=
        if tok.kind == "OP" and tok.value == "??=":
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 8+ operator '??='")

        # 5. nameof(...)
        if tok.value == "nameof" and nxt and nxt.value == "(" and (not prev or prev.value != "."):
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 6+ 'nameof(...)'")

        # 6. using static
        if tok.value == "using" and nxt and nxt.value == "static":
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 6+ 'using static'")

        # 7. Target-typed new()
        if tok.value == "new" and nxt and nxt.value == "(":
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 9+ target-typed 'new()'")

        # 8. System.Text.Json
        if (
            tok.value == "System"
            and idx + 4 < n
            and tokens[idx + 1].value == "."
            and tokens[idx + 2].value == "Text"
            and tokens[idx + 3].value == "."
            and tokens[idx + 4].value == "Json"
        ):
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden dependency 'System.Text.Json'")

        # 9. Pattern matching `is Type var`, `is not`, `is {`
        if tok.value == "is" and nxt is not None:
            if nxt.value in ("not", "{"):
                issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 7+ pattern matching 'is {nxt.value}'")
            else:
                after_type = parse_type_end(tokens, idx + 1)
                if after_type is not None and after_type < n:
                    after_tok = tokens[after_type]
                    # In C# 5.0, `expr is Type` cannot be followed by an identifier (e.g. `is Form f`)
                    if after_tok.kind == "IDENT":
                        issues.append(
                            f"{filename}:{tok.line}:{tok.col}: Forbidden C# 7+ pattern matching 'is ... {after_tok.value}'"
                        )

        # 10. Switch expressions (`expr switch { ... }`)
        if tok.value == "switch" and nxt and nxt.value != "(":
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 8+ switch expression")

        # 11. Expression-bodied members (`=>` outside lambdas/LINQ)
        if tok.kind == "OP" and tok.value == "=>":
            is_expr_body = False
            if prev and prev.value in ("get", "set", "add", "remove"):
                is_expr_body = True
            elif scope == "type" and not in_type_initializer:
                # Directly inside class/struct member declaration, not in a field initializer `= x => x;`
                is_expr_body = True
            elif prev and prev.value == ")" and (idx - 1) in match_rev:
                open_paren_idx = match_rev[idx - 1]
                before_open = tokens[open_paren_idx - 1] if open_paren_idx > 0 else None
                # In C# 5.0, a parenthesized lambda `(x) =>` is NEVER immediately preceded by an identifier
                # (except `async (x) =>` or `delegate` or method-call/expression delimiters like `(`, `=`, `,`, `return`).
                if before_open and before_open.kind == "IDENT":
                    is_expr_body = True
                elif before_open and before_open.value in ("bool", "int", "string", "void", "double", "float", "byte", "char", "object"):
                    is_expr_body = True
            if is_expr_body:
                issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 6+/7+ expression-bodied member '=>'")

        # 12. Inline `out var` and `out Type name` at call sites
        if tok.value == "out" and nxt is not None:
            if nxt.value == "var":
                issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 7+ inline 'out var'")
            elif scope == "body" or in_type_initializer:
                # Inside a method/property body or initializer: check if `out Type name`
                # (exclude typed lambda params like `(out int x) =>` and `delegate(out int x)` just in case)
                after_type = parse_type_end(tokens, idx + 1)
                if after_type is not None and after_type < n and tokens[after_type].kind == "IDENT":
                    # Confirm we're not in a `(out int x) =>` or `delegate(out int x)` parameter list
                    is_param_list = False
                    # Walk backwards to enclosing '('
                    paren_depth = 0
                    k = idx - 1
                    while k >= 0:
                        if tokens[k].value == ")":
                            paren_depth += 1
                        elif tokens[k].value == "(":
                            if paren_depth == 0:
                                close_p = match_fwd.get(k)
                                if close_p is not None and close_p + 1 < n and tokens[close_p + 1].value == "=>":
                                    is_param_list = True
                                if k > 0 and tokens[k - 1].value == "delegate":
                                    is_param_list = True
                                break
                            paren_depth -= 1
                        k -= 1
                    if not is_param_list:
                        issues.append(
                            f"{filename}:{tok.line}:{tok.col}: Forbidden C# 7+ inline 'out {nxt.value} {tokens[after_type].value}'"
                        )

        # 13. Auto-property initializers (`{ get; set; } = ...`)
        if tok.value == "}" and scope == "accessor" and nxt and nxt.value == "=":
            issues.append(f"{filename}:{tok.line}:{tok.col}: Forbidden C# 6+ auto-property initializer '}} ='")

        # Update scope tracking
        if scope == "type":
            if tok.value == "=" and not pending_brace_kind:
                in_type_initializer = True
            elif tok.value == ";" and not (prev and prev.value == "}"):
                in_type_initializer = False

        if tok.value in ("namespace",):
            pending_brace_kind = "namespace"
        elif tok.value in ("class", "struct", "interface", "enum") and (not prev or prev.value != "new"):
            # Note: `where T : class` does not open a class body
            if not (prev and prev.value == ":"):
                pending_brace_kind = "type"

        if tok.value == "{":
            if pending_brace_kind in ("namespace", "type"):
                brace_stack.append(pending_brace_kind)
                pending_brace_kind = None
                in_type_initializer = False
            elif scope == "type":
                if in_type_initializer:
                    brace_stack.append("body")
                else:
                    # Distinguish property/indexer/event `{ get; set; }` from method/ctor body `{ ... }`
                    # Look inside `{ ... }` up to matching `}` at depth 0 for `get`/`set`/`add`/`remove`
                    close_b = match_fwd.get(idx)
                    is_accessor = False
                    if close_b is not None:
                        j = idx + 1
                        d = 0
                        while j < close_b:
                            if tokens[j].value == "{":
                                d += 1
                            elif tokens[j].value == "}":
                                d -= 1
                            elif d == 0 and tokens[j].value in ("get", "set", "add", "remove"):
                                if j + 1 < close_b and tokens[j + 1].value in (";", "{", "=>"):
                                    is_accessor = True
                                    break
                            j += 1
                    brace_stack.append("accessor" if is_accessor else "body")
            else:
                brace_stack.append("body")
        elif tok.value == "}":
            if brace_stack:
                popped = brace_stack.pop()
                if popped == "body" and brace_stack and brace_stack[-1] == "type":
                    in_type_initializer = False

    return issues


# ---------------------------------------------------------------------------
# ScheduleEngine & AppConfig Reference Model (Exact Spec) + Unit Tests
# ---------------------------------------------------------------------------

class OverrideMode:
    NONE = "None"
    FORCE_ON = "ForceOn"
    FORCE_OFF = "ForceOff"


@dataclass
class ScheduleEvaluation:
    should_be_blackout: bool
    scheduled_active: bool
    state_changed: bool
    active_override: str


@dataclass
class PyAppConfig:
    blackout_all_monitors: bool = False
    selected_monitor_ids: List[str] = field(default_factory=list)
    schedule_enabled: bool = False
    trigger_hour: int = 23
    trigger_minute: int = 0
    disable_hour: int = 7
    disable_minute: int = 0
    active_days: List[bool] = field(default_factory=lambda: [True] * 7)  # 0=Sun..6=Sat
    hide_cursor_on_blackout: bool = True
    allow_escape_or_double_click_dismiss: bool = True
    enable_global_hotkey: bool = True
    start_minimized_to_tray: bool = False
    launch_at_startup: bool = False

    def is_monitor_id_selected(self, stable_id: str, device_name: str) -> bool:
        candidates = {s.lower() for s in self.selected_monitor_ids if s}
        if stable_id and stable_id.lower() in candidates:
            return True
        if device_name and device_name.lower() in candidates:
            return True
        return False

    @staticmethod
    def _escape_id(val: str) -> str:
        return val.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")

    @staticmethod
    def _unescape_id(val: str) -> str:
        # Process % escapes cleanly
        out = []
        i = 0
        while i < len(val):
            if val[i] == "%" and i + 2 < len(val):
                code = val[i + 1 : i + 3].upper()
                if code == "0A":
                    out.append("\n")
                    i += 3
                    continue
                if code == "0D":
                    out.append("\r")
                    i += 3
                    continue
                if code == "25":
                    out.append("%")
                    i += 3
                    continue
            out.append(val[i])
            i += 1
        return "".join(out)

    def save(self, path: str) -> None:
        lines = [
            f"BlackoutAllMonitors={str(self.blackout_all_monitors).lower()}",
            f"ScheduleEnabled={str(self.schedule_enabled).lower()}",
            f"TriggerHour={max(0, min(23, self.trigger_hour))}",
            f"TriggerMinute={max(0, min(59, self.trigger_minute))}",
            f"DisableHour={max(0, min(23, self.disable_hour))}",
            f"DisableMinute={max(0, min(59, self.disable_minute))}",
            "ActiveDays=" + ",".join("1" if d else "0" for d in self.active_days[:7]),
            f"HideCursorOnBlackout={str(self.hide_cursor_on_blackout).lower()}",
            f"AllowEscapeOrDoubleClickDismiss={str(self.allow_escape_or_double_click_dismiss).lower()}",
            f"EnableGlobalHotkey={str(self.enable_global_hotkey).lower()}",
            f"StartMinimizedToTray={str(self.start_minimized_to_tray).lower()}",
            f"LaunchAtStartup={str(self.launch_at_startup).lower()}",
        ]
        for mid in self.selected_monitor_ids:
            if mid:
                lines.append(f"MonitorId={self._escape_id(mid)}")
        tmp = path + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n")
        os.replace(tmp, path)

    @classmethod
    def load(cls, path: str) -> Tuple["PyAppConfig", bool]:
        cfg = cls()
        if not os.path.exists(path):
            return cfg, False
        with open(path, "r", encoding="utf-8") as f:
            raw_lines = f.read().splitlines()

        def parse_bool(v: str, default: bool) -> bool:
            vl = v.strip().lower()
            if vl in ("true", "1", "yes"):
                return True
            if vl in ("false", "0", "no"):
                return False
            return default

        def parse_int_clamped(v: str, lo: int, hi: int, default: int) -> int:
            try:
                val = int(v.strip())
                return max(lo, min(hi, val))
            except ValueError:
                return default

        for raw in raw_lines:
            line = raw.strip()
            if not line or line.startswith("#") or line.startswith(";"):
                continue
            eq = line.find("=")
            if eq <= 0:
                continue
            key = line[:eq].strip()
            val = line[eq + 1 :]
            if key == "BlackoutAllMonitors":
                cfg.blackout_all_monitors = parse_bool(val, cfg.blackout_all_monitors)
            elif key == "ScheduleEnabled":
                cfg.schedule_enabled = parse_bool(val, cfg.schedule_enabled)
            elif key == "TriggerHour":
                cfg.trigger_hour = parse_int_clamped(val, 0, 23, cfg.trigger_hour)
            elif key == "TriggerMinute":
                cfg.trigger_minute = parse_int_clamped(val, 0, 59, cfg.trigger_minute)
            elif key == "DisableHour":
                cfg.disable_hour = parse_int_clamped(val, 0, 23, cfg.disable_hour)
            elif key == "DisableMinute":
                cfg.disable_minute = parse_int_clamped(val, 0, 59, cfg.disable_minute)
            elif key == "ActiveDays":
                parts = [p.strip() for p in val.split(",")]
                if len(parts) == 7:
                    cfg.active_days = [parse_bool(p, True) for p in parts]
            elif key == "HideCursorOnBlackout":
                cfg.hide_cursor_on_blackout = parse_bool(val, cfg.hide_cursor_on_blackout)
            elif key == "AllowEscapeOrDoubleClickDismiss":
                cfg.allow_escape_or_double_click_dismiss = parse_bool(val, cfg.allow_escape_or_double_click_dismiss)
            elif key == "EnableGlobalHotkey":
                cfg.enable_global_hotkey = parse_bool(val, cfg.enable_global_hotkey)
            elif key == "StartMinimizedToTray":
                cfg.start_minimized_to_tray = parse_bool(val, cfg.start_minimized_to_tray)
            elif key == "LaunchAtStartup":
                cfg.launch_at_startup = parse_bool(val, cfg.launch_at_startup)
            elif key == "MonitorId":
                mid = cls._unescape_id(val)
                if mid:
                    cfg.selected_monitor_ids.append(mid)

        return cfg, True


def dotnet_day_of_week(dt: datetime.datetime) -> int:
    """Convert Python datetime weekday (Mon=0..Sun=6) to .NET DayOfWeek (Sun=0..Sat=6)."""
    return (dt.weekday() + 1) % 7


class PyScheduleEngine:
    def __init__(self) -> None:
        self._last_scheduled_active: Optional[bool] = None
        self._override_mode: str = OverrideMode.NONE
        self._current_blackout_state: bool = False

    @property
    def current_override(self) -> str:
        return self._override_mode

    @property
    def current_blackout_state(self) -> bool:
        return self._current_blackout_state

    @staticmethod
    def is_within_schedule(config: PyAppConfig, local_now: datetime.datetime) -> bool:
        if not config.schedule_enabled:
            return False
        trigger_mins = config.trigger_hour * 60 + config.trigger_minute
        disable_mins = config.disable_hour * 60 + config.disable_minute
        if trigger_mins == disable_mins:
            return False

        tod_secs = (
            local_now.hour * 3600
            + local_now.minute * 60
            + local_now.second
            + local_now.microsecond / 1_000_000.0
        )
        trigger_secs = trigger_mins * 60
        disable_secs = disable_mins * 60

        today = dotnet_day_of_week(local_now)
        yesterday = (today + 6) % 7

        if trigger_secs < disable_secs:
            return bool(config.active_days[today]) and (trigger_secs <= tod_secs < disable_secs)
        else:
            return (tod_secs >= trigger_secs and bool(config.active_days[today])) or (
                tod_secs < disable_secs and bool(config.active_days[yesterday])
            )

    def evaluate(self, local_now: datetime.datetime, config: PyAppConfig) -> ScheduleEvaluation:
        scheduled_active = self.is_within_schedule(config, local_now)
        if self._last_scheduled_active is not None and scheduled_active != self._last_scheduled_active:
            self._override_mode = OverrideMode.NONE
        self._last_scheduled_active = scheduled_active

        if self._override_mode == OverrideMode.FORCE_ON:
            should_be = True
        elif self._override_mode == OverrideMode.FORCE_OFF:
            should_be = False
        else:
            should_be = scheduled_active

        state_changed = should_be != self._current_blackout_state
        self._current_blackout_state = should_be
        return ScheduleEvaluation(
            should_be_blackout=should_be,
            scheduled_active=scheduled_active,
            state_changed=state_changed,
            active_override=self._override_mode,
        )

    def set_manual_blackout(self, on: bool, local_now: datetime.datetime, config: PyAppConfig) -> None:
        scheduled_active = self.is_within_schedule(config, local_now)
        self._last_scheduled_active = scheduled_active
        if on:
            self._override_mode = OverrideMode.NONE if scheduled_active else OverrideMode.FORCE_ON
        else:
            self._override_mode = OverrideMode.FORCE_OFF if scheduled_active else OverrideMode.NONE
        self._current_blackout_state = on

    def clear_override(self) -> None:
        self._override_mode = OverrideMode.NONE

    def reset_tracking(self) -> None:
        self._last_scheduled_active = None
        self._override_mode = OverrideMode.NONE
        self._current_blackout_state = False


class ScheduleAndConfigUnitTests(unittest.TestCase):
    def _make_cfg(
        self,
        enabled: bool = True,
        th: int = 23,
        tm: int = 0,
        dh: int = 7,
        dm: int = 0,
        days: Optional[List[bool]] = None,
    ) -> PyAppConfig:
        return PyAppConfig(
            schedule_enabled=enabled,
            trigger_hour=th,
            trigger_minute=tm,
            disable_hour=dh,
            disable_minute=dm,
            active_days=days if days is not None else [True] * 7,
        )

    def test_01_disabled_schedule_is_false(self) -> None:
        cfg = self._make_cfg(enabled=False)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 23, 30)))

    def test_02_equal_trigger_and_disable_is_false(self) -> None:
        cfg = self._make_cfg(th=23, tm=0, dh=23, dm=0)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 23, 0)))
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 12, 0)))

    def test_03_equal_midnight_is_false(self) -> None:
        cfg = self._make_cfg(th=0, tm=0, dh=0, dm=0)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 0, 0)))

    def test_04_same_day_before_trigger(self) -> None:
        cfg = self._make_cfg(th=9, tm=0, dh=17, dm=0)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 8, 59, 59)))

    def test_05_same_day_exact_trigger_inclusive(self) -> None:
        cfg = self._make_cfg(th=9, tm=0, dh=17, dm=0)
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 9, 0, 0)))

    def test_06_same_day_middle(self) -> None:
        cfg = self._make_cfg(th=9, tm=0, dh=17, dm=0)
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 13, 15, 0)))

    def test_07_same_day_one_second_before_disable(self) -> None:
        cfg = self._make_cfg(th=9, tm=0, dh=17, dm=0)
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 16, 59, 59)))

    def test_08_same_day_exact_disable_exclusive(self) -> None:
        cfg = self._make_cfg(th=9, tm=0, dh=17, dm=0)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 17, 0, 0)))

    def test_09_same_day_inactive_day(self) -> None:
        # 2026-12-04 is Friday (DayOfWeek 5)
        days = [True] * 7
        days[5] = False
        cfg = self._make_cfg(th=9, tm=0, dh=17, dm=0, days=days)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 12, 0)))

    def test_10_overnight_before_trigger(self) -> None:
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 22, 59, 59)))

    def test_11_overnight_exact_trigger_inclusive(self) -> None:
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0)
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 23, 0, 0)))

    def test_12_overnight_fri_night_uses_friday_day(self) -> None:
        # Only Friday (index 5) enabled; Saturday (index 6) disabled
        days = [False] * 7
        days[5] = True
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0, days=days)
        # Fri 2026-12-04 23:30 -> Friday active -> True
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 23, 30)))

    def test_13_overnight_sat_early_morning_uses_friday_day(self) -> None:
        # Only Friday (5) enabled; Saturday (6) disabled
        days = [False] * 7
        days[5] = True
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0, days=days)
        # Sat 2026-12-05 02:00 -> uses Friday's ActiveDays -> True!
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 2, 0)))

    def test_14_overnight_sat_0659_uses_friday_day(self) -> None:
        days = [False] * 7
        days[5] = True
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0, days=days)
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 6, 59, 59)))

    def test_15_overnight_sat_0700_exclusive(self) -> None:
        days = [False] * 7
        days[5] = True
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0, days=days)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 7, 0, 0)))

    def test_16_overnight_sat_0200_false_when_fri_off_and_sat_on(self) -> None:
        days = [False] * 7
        days[6] = True  # Saturday only
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0, days=days)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 2, 0)))
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 23, 30)))

    def test_17_overnight_sunday_morning_wraps_to_saturday(self) -> None:
        # 2026-12-06 is Sunday (0), Saturday is 6
        days = [False] * 7
        days[6] = True
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0, days=days)
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 6, 3, 0)))
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 6, 23, 30)))

    def test_18_overnight_crossing_midnight_minute_boundary(self) -> None:
        cfg = self._make_cfg(th=23, tm=59, dh=0, dm=1)
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 23, 58, 59)))
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 4, 23, 59, 0)))
        self.assertTrue(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 0, 0, 59)))
        self.assertFalse(PyScheduleEngine.is_within_schedule(cfg, datetime.datetime(2026, 12, 5, 0, 1, 0)))

    def test_19_early_wakeup_force_off_stays_off_until_0700_and_rearms_for_2300(self) -> None:
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0)
        eng = PyScheduleEngine()
        ev = eng.evaluate(datetime.datetime(2026, 12, 5, 6, 14), cfg)
        self.assertTrue(ev.should_be_blackout)

        # User wakes early at 06:15 and turns blackout off
        eng.set_manual_blackout(False, datetime.datetime(2026, 12, 5, 6, 15), cfg)
        self.assertEqual(eng.current_override, OverrideMode.FORCE_OFF)
        self.assertFalse(eng.current_blackout_state)

        # 1 second later and at 06:59, stays off
        ev2 = eng.evaluate(datetime.datetime(2026, 12, 5, 6, 15, 1), cfg)
        self.assertFalse(ev2.should_be_blackout)
        self.assertEqual(ev2.active_override, OverrideMode.FORCE_OFF)
        ev3 = eng.evaluate(datetime.datetime(2026, 12, 5, 6, 59, 59), cfg)
        self.assertFalse(ev3.should_be_blackout)

        # At 07:00 scheduled active transitions True -> False: clears ForceOff
        ev4 = eng.evaluate(datetime.datetime(2026, 12, 5, 7, 0, 0), cfg)
        self.assertFalse(ev4.should_be_blackout)
        self.assertFalse(ev4.scheduled_active)
        self.assertEqual(ev4.active_override, OverrideMode.NONE)

        # At 23:00 re-arms and triggers True automatically!
        ev5 = eng.evaluate(datetime.datetime(2026, 12, 5, 23, 0, 0), cfg)
        self.assertTrue(ev5.should_be_blackout)
        self.assertTrue(ev5.state_changed)
        self.assertEqual(ev5.active_override, OverrideMode.NONE)

    def test_20_early_bedtime_force_on_stays_on_into_2300_and_turns_off_at_0700(self) -> None:
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0)
        eng = PyScheduleEngine()
        ev = eng.evaluate(datetime.datetime(2026, 12, 5, 21, 59), cfg)
        self.assertFalse(ev.should_be_blackout)

        # User turns blackout on early at 22:00
        eng.set_manual_blackout(True, datetime.datetime(2026, 12, 5, 22, 0), cfg)
        self.assertEqual(eng.current_override, OverrideMode.FORCE_ON)
        self.assertTrue(eng.current_blackout_state)

        # Stays on at 22:30
        ev2 = eng.evaluate(datetime.datetime(2026, 12, 5, 22, 30), cfg)
        self.assertTrue(ev2.should_be_blackout)
        self.assertEqual(ev2.active_override, OverrideMode.FORCE_ON)

        # At 23:00 transition False -> True: clears ForceOn, stays blacked out
        ev3 = eng.evaluate(datetime.datetime(2026, 12, 5, 23, 0), cfg)
        self.assertTrue(ev3.should_be_blackout)
        self.assertFalse(ev3.state_changed)
        self.assertEqual(ev3.active_override, OverrideMode.NONE)

        # At 07:00 next morning turns off automatically
        ev4 = eng.evaluate(datetime.datetime(2026, 12, 6, 7, 0), cfg)
        self.assertFalse(ev4.should_be_blackout)
        self.assertTrue(ev4.state_changed)

    def test_21_manual_force_on_with_schedule_disabled_persists(self) -> None:
        cfg = self._make_cfg(enabled=False)
        eng = PyScheduleEngine()
        eng.set_manual_blackout(True, datetime.datetime(2026, 12, 5, 23, 0), cfg)
        ev = eng.evaluate(datetime.datetime(2026, 12, 6, 8, 0), cfg)
        self.assertTrue(ev.should_be_blackout)
        self.assertEqual(ev.active_override, OverrideMode.FORCE_ON)

    def test_22_same_day_force_off_rearms_next_day(self) -> None:
        cfg = self._make_cfg(th=9, tm=0, dh=17, dm=0)
        eng = PyScheduleEngine()
        eng.evaluate(datetime.datetime(2026, 12, 5, 9, 30), cfg)
        eng.set_manual_blackout(False, datetime.datetime(2026, 12, 5, 10, 0), cfg)
        self.assertFalse(eng.evaluate(datetime.datetime(2026, 12, 5, 14, 0), cfg).should_be_blackout)
        self.assertFalse(eng.evaluate(datetime.datetime(2026, 12, 5, 17, 0), cfg).should_be_blackout)
        self.assertTrue(eng.evaluate(datetime.datetime(2026, 12, 6, 9, 0), cfg).should_be_blackout)

    def test_23_set_manual_matching_scheduled_clears_override(self) -> None:
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0)
        eng = PyScheduleEngine()
        eng.set_manual_blackout(False, datetime.datetime(2026, 12, 5, 23, 30), cfg)
        self.assertEqual(eng.current_override, OverrideMode.FORCE_OFF)
        eng.set_manual_blackout(True, datetime.datetime(2026, 12, 5, 23, 35), cfg)
        self.assertEqual(eng.current_override, OverrideMode.NONE)

        eng.set_manual_blackout(True, datetime.datetime(2026, 12, 5, 12, 0), cfg)
        self.assertEqual(eng.current_override, OverrideMode.FORCE_ON)
        eng.set_manual_blackout(False, datetime.datetime(2026, 12, 5, 12, 5), cfg)
        self.assertEqual(eng.current_override, OverrideMode.NONE)

    def test_24_clear_override_restores_scheduled_state(self) -> None:
        cfg = self._make_cfg(th=23, tm=0, dh=7, dm=0)
        eng = PyScheduleEngine()
        eng.set_manual_blackout(False, datetime.datetime(2026, 12, 5, 23, 30), cfg)
        eng.clear_override()
        ev = eng.evaluate(datetime.datetime(2026, 12, 5, 23, 31), cfg)
        self.assertTrue(ev.should_be_blackout)
        self.assertEqual(ev.active_override, OverrideMode.NONE)

    def test_25_ini_round_trip_with_special_monitor_ids(self) -> None:
        special_ids = [
            r"\\?\DISPLAY#DELA1B2#5&1234&0&UID4352",
            r"\\?\DISPLAY#GSM5B09#4&29a1c3f&0&UID265988#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            r"\\.\DISPLAY2;comma,equals=test%25",
        ]
        cfg = PyAppConfig(
            blackout_all_monitors=False,
            selected_monitor_ids=list(special_ids),
            schedule_enabled=True,
            trigger_hour=22,
            trigger_minute=45,
            disable_hour=6,
            disable_minute=30,
            active_days=[False, True, True, True, True, True, False],
            hide_cursor_on_blackout=False,
            allow_escape_or_double_click_dismiss=True,
            enable_global_hotkey=False,
            start_minimized_to_tray=True,
            launch_at_startup=True,
        )
        with tempfile.TemporaryDirectory() as td:
            ini_path = os.path.join(td, "MonitorBlackout.ini")
            cfg.save(ini_path)
            loaded, existed = PyAppConfig.load(ini_path)
            self.assertTrue(existed)
            self.assertEqual(loaded.selected_monitor_ids, special_ids)
            self.assertEqual(loaded.trigger_hour, 22)
            self.assertEqual(loaded.trigger_minute, 45)
            self.assertEqual(loaded.disable_hour, 6)
            self.assertEqual(loaded.disable_minute, 30)
            self.assertEqual(loaded.active_days, [False, True, True, True, True, True, False])
            self.assertFalse(loaded.hide_cursor_on_blackout)
            self.assertTrue(loaded.start_minimized_to_tray)
            self.assertTrue(loaded.is_monitor_id_selected(special_ids[0].lower(), r"\\.\DISPLAY9"))

    def test_26_ini_missing_file_returns_defaults(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            cfg, existed = PyAppConfig.load(os.path.join(td, "does_not_exist.ini"))
            self.assertFalse(existed)
            self.assertFalse(cfg.schedule_enabled)
            self.assertFalse(cfg.blackout_all_monitors)
            self.assertEqual(cfg.trigger_hour, 23)
            self.assertEqual(cfg.trigger_minute, 0)
            self.assertEqual(cfg.disable_hour, 7)
            self.assertEqual(cfg.disable_minute, 0)
            self.assertEqual(cfg.active_days, [True] * 7)
            self.assertTrue(cfg.hide_cursor_on_blackout)
            self.assertTrue(cfg.allow_escape_or_double_click_dismiss)
            self.assertTrue(cfg.enable_global_hotkey)

    def test_27_ini_corrupt_values_are_clamped_and_safe(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            ini_path = os.path.join(td, "corrupt.ini")
            with open(ini_path, "w", encoding="utf-8") as f:
                f.write(
                    "# comment\n"
                    "; semicolon comment\n"
                    "NoEqualsHere\n"
                    "TriggerHour=99\n"
                    "TriggerMinute=-5\n"
                    "DisableHour=abc\n"
                    "DisableMinute=120\n"
                    "ScheduleEnabled=notabool\n"
                    "ActiveDays=1,0\n"
                )
            cfg, existed = PyAppConfig.load(ini_path)
            self.assertTrue(existed)
            self.assertEqual(cfg.trigger_hour, 23)
            self.assertEqual(cfg.trigger_minute, 0)
            self.assertEqual(cfg.disable_hour, 7)
            self.assertEqual(cfg.disable_minute, 59)
            self.assertFalse(cfg.schedule_enabled)
            self.assertEqual(cfg.active_days, [True] * 7)


# ---------------------------------------------------------------------------
# Project File, Contract, Binary .cur, Manifest & Batch Validators
# ---------------------------------------------------------------------------

EXPECTED_FILES = [
    os.path.join("src", "AppConfig.cs"),
    os.path.join("src", "ScheduleEngine.cs"),
    os.path.join("src", "StartupManager.cs"),
    os.path.join("src", "NativeMethods.cs"),
    os.path.join("src", "MonitorInfoItem.cs"),
    os.path.join("src", "BlackoutOverlayForm.cs"),
    os.path.join("src", "BlackoutManager.cs"),
    os.path.join("src", "HotkeyWindow.cs"),
    os.path.join("src", "Program.cs"),
    os.path.join("src", "MainForm.cs"),
    os.path.join("src", "app.manifest"),
    "MonitorBlackout.bat",
    "Build.bat",
    "README.md",
]


def read_text(path: str) -> str:
    with open(path, "r", encoding="utf-8-sig") as f:
        return f.read()


def check_files_exist() -> List[str]:
    errors: List[str] = []
    for rel in EXPECTED_FILES:
        full = os.path.join(PROJECT_ROOT, rel)
        if not os.path.isfile(full):
            errors.append(f"Missing expected file: {rel}")
    return errors


def check_all_csharp_files() -> Tuple[List[str], Dict[str, str]]:
    issues: List[str] = []
    sources: Dict[str, str] = {}
    if not os.path.isdir(SRC_DIR):
        return [f"Missing src directory: {SRC_DIR}"], sources

    cs_files = sorted(f for f in os.listdir(SRC_DIR) if f.endswith(".cs"))
    if not cs_files:
        return ["No .cs files found in src/"], sources

    for name in cs_files:
        full = os.path.join(SRC_DIR, name)
        src = read_text(full)
        sources[name] = src
        issues.extend(lint_csharp_5(src, name))
        if not re.search(r"\bnamespace\s+MonitorBlackout\b", src):
            issues.append(f"{name}: Missing 'namespace MonitorBlackout'")
    return issues, sources


def check_contracts(sources: Dict[str, str]) -> List[str]:
    issues: List[str] = []

    required_symbols: Dict[str, List[Tuple[str, str]]] = {
        "AppConfig.cs": [
            (r"public\s+sealed\s+class\s+AppConfig\b", "public sealed class AppConfig"),
            (r"\bBlackoutAllMonitors\b", "BlackoutAllMonitors"),
            (r"\bSelectedMonitorIds\b", "SelectedMonitorIds"),
            (r"\bScheduleEnabled\b", "ScheduleEnabled"),
            (r"\bTriggerHour\b", "TriggerHour"),
            (r"\bTriggerMinute\b", "TriggerMinute"),
            (r"\bDisableHour\b", "DisableHour"),
            (r"\bDisableMinute\b", "DisableMinute"),
            (r"\bActiveDays\b", "ActiveDays"),
            (r"\bHideCursorOnBlackout\b", "HideCursorOnBlackout"),
            (r"\bAllowEscapeOrDoubleClickDismiss\b", "AllowEscapeOrDoubleClickDismiss"),
            (r"\bEnableGlobalHotkey\b", "EnableGlobalHotkey"),
            (r"\bStartMinimizedToTray\b", "StartMinimizedToTray"),
            (r"\bLaunchAtStartup\b", "LaunchAtStartup"),
            (r"public\s+static\s+string\s+GetDefaultConfigPath\s*\(", "GetDefaultConfigPath()"),
            (r"public\s+static\s+AppConfig\s+Load\s*\(\s*string\s+\w+\s*,\s*out\s+bool\s+\w+\s*\)", "Load(string, out bool)"),
            (r"public\s+void\s+Save\s*\(\s*string\s+\w+\s*\)", "Save(string)"),
            (r"public\s+bool\s+IsMonitorIdSelected\s*\(\s*string\s+\w+\s*,\s*string\s+\w+\s*\)", "IsMonitorIdSelected(string, string)"),
        ],
        "ScheduleEngine.cs": [
            (r"public\s+enum\s+OverrideMode\b", "public enum OverrideMode"),
            (r"\bNone\b", "OverrideMode.None"),
            (r"\bForceOn\b", "OverrideMode.ForceOn"),
            (r"\bForceOff\b", "OverrideMode.ForceOff"),
            (r"public\s+sealed\s+class\s+ScheduleEvaluation\b", "public sealed class ScheduleEvaluation"),
            (r"\bShouldBeBlackout\b", "ShouldBeBlackout"),
            (r"\bScheduledActive\b", "ScheduledActive"),
            (r"\bStateChanged\b", "StateChanged"),
            (r"\bActiveOverride\b", "ActiveOverride"),
            (r"public\s+sealed\s+class\s+ScheduleEngine\b", "public sealed class ScheduleEngine"),
            (r"\bCurrentOverride\b", "CurrentOverride"),
            (r"\bCurrentBlackoutState\b", "CurrentBlackoutState"),
            (r"public\s+static\s+bool\s+IsWithinSchedule\s*\(", "IsWithinSchedule"),
            (r"public\s+ScheduleEvaluation\s+Evaluate\s*\(", "Evaluate"),
            (r"public\s+void\s+SetManualBlackout\s*\(", "SetManualBlackout"),
            (r"public\s+void\s+ClearOverride\s*\(", "ClearOverride"),
            (r"public\s+void\s+ResetTracking\s*\(", "ResetTracking"),
            (r"public\s+static\s+string\s+GetScheduleSummary\s*\(", "GetScheduleSummary"),
            (r"public\s+static\s+string\s+GetNextTransitionText\s*\(", "GetNextTransitionText"),
        ],
        "StartupManager.cs": [
            (r"public\s+static\s+class\s+StartupManager\b", "public static class StartupManager"),
            (r"public\s+static\s+bool\s+IsEnabled\s*\(", "IsEnabled()"),
            (r"public\s+static\s+bool\s+SetEnabled\s*\(\s*bool\s+\w+\s*,\s*string\s+\w+\s*,\s*bool\s+\w+\s*,\s*out\s+string\s+\w+\s*\)", "SetEnabled(bool, string, bool, out string)"),
        ],
        "NativeMethods.cs": [
            (r"internal\s+static\s+class\s+NativeMethods\b", "internal static class NativeMethods"),
            (r"public\s+static\s+void\s+EnablePerMonitorDpiAwareness\s*\(", "EnablePerMonitorDpiAwareness()"),
            (r"\bEnumDisplayMonitors\b", "EnumDisplayMonitors"),
            (r"\bGetMonitorInfo\b", "GetMonitorInfo"),
            (r"\bEnumDisplayDevices\b", "EnumDisplayDevices"),
            (r"\bSetWindowPos\b", "SetWindowPos"),
            (r"\bRegisterHotKey\b", "RegisterHotKey"),
            (r"\bUnregisterHotKey\b", "UnregisterHotKey"),
            (r"\bDestroyIcon\b", "DestroyIcon"),
            (r"\bMONITORINFOEX\b", "MONITORINFOEX"),
            (r"\bDISPLAY_DEVICE\b", "DISPLAY_DEVICE"),
            (r"\bHWND_TOPMOST\b", "HWND_TOPMOST"),
            (r"\bSWP_NOACTIVATE\b", "SWP_NOACTIVATE"),
            (r"\bSWP_SHOWWINDOW\b", "SWP_SHOWWINDOW"),
            (r"\bWS_EX_TOOLWINDOW\b", "WS_EX_TOOLWINDOW"),
            (r"\bWS_EX_TOPMOST\b", "WS_EX_TOPMOST"),
            (r"\bWM_HOTKEY\b", "WM_HOTKEY"),
            (r"\bWM_DPICHANGED\b", "WM_DPICHANGED"),
            (r"\bMOD_ALT\b", "MOD_ALT"),
            (r"\bMOD_CONTROL\b", "MOD_CONTROL"),
            (r"\bMOD_NOREPEAT\b", "MOD_NOREPEAT"),
        ],
        "MonitorInfoItem.cs": [
            (r"public\s+sealed\s+class\s+MonitorInfoItem\b", "public sealed class MonitorInfoItem"),
            (r"\bIndex\b", "Index"),
            (r"\bDeviceName\b", "DeviceName"),
            (r"\bStableId\b", "StableId"),
            (r"\bFriendlyName\b", "FriendlyName"),
            (r"\bBounds\b", "Bounds"),
            (r"\bIsPrimary\b", "IsPrimary"),
            (r"\bDisplayLabel\b", "DisplayLabel"),
            (r"public\s+static\s+List<MonitorInfoItem>\s+EnumerateMonitors\s*\(", "EnumerateMonitors()"),
        ],
        "BlackoutOverlayForm.cs": [
            (r"public\s+sealed\s+class\s+BlackoutOverlayForm\s*:\s*Form\b", "public sealed class BlackoutOverlayForm : Form"),
            (r"\bDismissRequested\b", "DismissRequested"),
            (r"\bShowWithoutActivation\b", "ShowWithoutActivation"),
            (r"\bWM_DPICHANGED\b", "WM_DPICHANGED"),
        ],
        "BlackoutManager.cs": [
            (r"public\s+sealed\s+class\s+BlackoutManager\s*:\s*IDisposable\b", "public sealed class BlackoutManager : IDisposable"),
            (r"\bIsBlackoutActive\b", "IsBlackoutActive"),
            (r"\bActiveOverlayCount\b", "ActiveOverlayCount"),
            (r"event\s+EventHandler\s+DismissRequested\b", "DismissRequested"),
            (r"public\s+void\s+Activate\s*\(", "Activate"),
            (r"public\s+void\s+Deactivate\s*\(", "Deactivate"),
            (r"public\s+void\s+RefreshOverlays\s*\(", "RefreshOverlays"),
            (r"public\s+void\s+ReassertTopMost\s*\(", "ReassertTopMost"),
            (r"public\s+void\s+ShowIdentifyBadges\s*\(", "ShowIdentifyBadges"),
        ],
        "HotkeyWindow.cs": [
            (r"public\s+sealed\s+class\s+HotkeyWindow\s*:\s*NativeWindow\s*,\s*IDisposable\b", "public sealed class HotkeyWindow : NativeWindow, IDisposable"),
            (r"\bIsRegistered\b", "IsRegistered"),
            (r"event\s+EventHandler\s+HotkeyPressed\b", "HotkeyPressed"),
            (r"public\s+bool\s+RegisterCtrlAltB\s*\(", "RegisterCtrlAltB()"),
            (r"public\s+void\s+Unregister\s*\(", "Unregister()"),
            (r"public\s+void\s+Dispose\s*\(", "Dispose()"),
        ],
        "Program.cs": [
            (r"EnablePerMonitorDpiAwareness\s*\(", "EnablePerMonitorDpiAwareness()"),
            (r"\bMutex\b", "Mutex"),
            (r"\bEventWaitHandle\b", "EventWaitHandle"),
            (r"--minimized", "--minimized"),
            (r"--blackout", "--blackout"),
        ],
        "MainForm.cs": [
            (r"class\s+MainForm\s*:\s*Form\b", "MainForm : Form"),
            (r"SystemEvents\.DisplaySettingsChanged\s*\+=", "DisplaySettingsChanged subscribe"),
            (r"SystemEvents\.DisplaySettingsChanged\s*-=", "DisplaySettingsChanged unsubscribe"),
            (r"SystemEvents\.PowerModeChanged\s*\+=", "PowerModeChanged subscribe"),
            (r"SystemEvents\.PowerModeChanged\s*-=", "PowerModeChanged unsubscribe"),
            (r"DestroyIcon\s*\(", "DestroyIcon()"),
        ],
    }

    for fname, checks in required_symbols.items():
        src = sources.get(fname)
        if src is None:
            continue
        # Strip comments/strings for symbol matching except for literal CLI flags in Program.cs
        for pattern, desc in checks:
            if not re.search(pattern, src):
                issues.append(f"Contract check failed in {fname}: missing {desc}")

    # Cross-check member calls from Program.cs & MainForm.cs against declared classes
    declared_members: Dict[str, set] = {}
    class_to_file = {
        "AppConfig": "AppConfig.cs",
        "ScheduleEngine": "ScheduleEngine.cs",
        "ScheduleEvaluation": "ScheduleEngine.cs",
        "StartupManager": "StartupManager.cs",
        "NativeMethods": "NativeMethods.cs",
        "MonitorInfoItem": "MonitorInfoItem.cs",
        "BlackoutOverlayForm": "BlackoutOverlayForm.cs",
        "BlackoutManager": "BlackoutManager.cs",
        "HotkeyWindow": "HotkeyWindow.cs",
    }
    for cls, fname in class_to_file.items():
        src = sources.get(fname, "")
        toks, _ = tokenize_csharp(src)
        declared_members[cls] = {t.value for t in toks if t.kind in ("IDENT", "KEYWORD")}

    # Check static calls like AppConfig.Foo, StartupManager.Bar, ScheduleEngine.Baz, MonitorInfoItem.Qux, NativeMethods.X
    for caller in ("Program.cs", "MainForm.cs"):
        src = sources.get(caller, "")
        if not src:
            continue
        toks, _ = tokenize_csharp(src)
        for i in range(len(toks) - 2):
            if toks[i].value in declared_members and toks[i + 1].value == "." and toks[i + 2].kind == "IDENT":
                cls = toks[i].value
                member = toks[i + 2].value
                if member not in declared_members[cls]:
                    issues.append(f"Cross-file symbol mismatch in {caller}:{toks[i].line}: '{cls}.{member}' not found in {class_to_file[cls]}")

    # Cross-check instance calls for known typed fields/locals in MainForm.cs
    main_src = sources.get("MainForm.cs", "")
    if main_src:
        var_types: Dict[str, str] = {}
        for cls in ("AppConfig", "ScheduleEngine", "BlackoutManager", "HotkeyWindow", "MonitorInfoItem"):
            for m in re.finditer(rf"\b{cls}\s+([A-Za-z_]\w*)\b", main_src):
                var_types[m.group(1)] = cls
        toks, _ = tokenize_csharp(main_src)
        for i in range(len(toks) - 2):
            vname = toks[i].value
            if vname in var_types and toks[i + 1].value == "." and toks[i + 2].kind == "IDENT":
                cls = var_types[vname]
                member = toks[i + 2].value
                if member not in declared_members[cls] and member not in {"Equals", "GetHashCode", "GetType", "ToString", "Dispose"}:
                    issues.append(
                        f"Cross-file symbol mismatch in MainForm.cs:{toks[i].line}: '{vname}.{member}' ({cls}) not found in {class_to_file[cls]}"
                    )

    # Cross-check ScheduleEngine & AppConfig implementation invariants
    sched_src = sources.get("ScheduleEngine.cs", "")
    if sched_src:
        if "_lastScheduledActive" not in sched_src and "lastScheduledActive" not in sched_src:
            issues.append("ScheduleEngine.cs: Missing scheduled active transition tracking field")
        if "AddDays(-1)" not in sched_src and "+ 6) % 7" not in sched_src and "+ 6)%7" not in sched_src:
            issues.append("ScheduleEngine.cs: Overnight yesterday DayOfWeek calculation not clearly present")

    cfg_src = sources.get("AppConfig.cs", "")
    if cfg_src:
        if "GetDefaultConfigPath" in cfg_src and "MonitorBlackout.ini" not in cfg_src:
            issues.append("AppConfig.cs: Missing 'MonitorBlackout.ini' in default config path")
        if "Replace" not in cfg_src and "Move" not in cfg_src:
            issues.append("AppConfig.cs: Save() should perform atomic temp file Replace/Move")

    return issues


def check_cursor_binary(sources: Dict[str, str]) -> List[str]:
    issues: List[str] = []
    src = sources.get("BlackoutOverlayForm.cs")
    if src is None:
        return ["BlackoutOverlayForm.cs not found for .cur validation"]

    # Find byte[] array initializer containing CUR header bytes
    match = re.search(r"byte\s*\[\s*\]\s+\w+\s*=\s*(?:new\s+byte\s*\[\s*\]\s*)?\{([^}]+)\}", src, re.DOTALL)
    if not match:
        return ["BlackoutOverlayForm.cs: Could not find byte[] array literal for 1x1 transparent .cur cursor"]

    body = match.group(1)
    # Strip C# comments inside array
    body = re.sub(r"//[^\n]*", "", body)
    body = re.sub(r"/\*.*?\*/", "", body, flags=re.DOTALL)

    raw_items = [x.strip() for x in body.split(",") if x.strip()]
    parsed_bytes: List[int] = []
    for item in raw_items:
        try:
            val = int(item, 0)
            if not (0 <= val <= 255):
                issues.append(f"BlackoutOverlayForm.cs: Cursor byte out of range: {item}")
                return issues
            parsed_bytes.append(val)
        except ValueError:
            issues.append(f"BlackoutOverlayForm.cs: Non-literal byte in cursor array: {item}")
            return issues

    data = bytes(parsed_bytes)
    if len(data) < 22 + 40:
        return [f"BlackoutOverlayForm.cs: Cursor byte array too short ({len(data)} bytes)"]

    reserved, cur_type, count = struct.unpack_from("<HHH", data, 0)
    if reserved != 0:
        issues.append(f"CUR ICONDIR reserved={reserved}, expected 0")
    if cur_type != 2:
        issues.append(f"CUR ICONDIR type={cur_type}, expected 2 (CUR)")
    if count != 1:
        issues.append(f"CUR ICONDIR count={count}, expected 1")

    width, height, color_count, entry_res, hotspot_x, hotspot_y, bytes_in_res, image_offset = struct.unpack_from(
        "<BBBBHHII", data, 6
    )
    if width != 1 or height != 1:
        issues.append(f"CUR ICONDIRENTRY dimensions={width}x{height}, expected 1x1")
    if color_count != 0 or entry_res != 0:
        issues.append(f"CUR ICONDIRENTRY colorCount={color_count}, reserved={entry_res}, expected 0, 0")
    if image_offset != 22:
        issues.append(f"CUR ICONDIRENTRY imageOffset={image_offset}, expected 22")
    if bytes_in_res != len(data) - image_offset:
        issues.append(f"CUR bytesInRes={bytes_in_res} does not match remaining payload {len(data) - image_offset}")
    if bytes_in_res != 48:
        issues.append(f"CUR bytesInRes={bytes_in_res}, expected 48 (40 BITMAPINFOHEADER + 4 XOR + 4 AND)")

    (
        bi_size,
        bi_width,
        bi_height,
        bi_planes,
        bi_bit_count,
        bi_compression,
        bi_size_image,
        _xppm,
        _yppm,
        _clr_used,
        _clr_imp,
    ) = struct.unpack_from("<IiiHHIIiiII", data, image_offset)

    if bi_size != 40:
        issues.append(f"CUR BITMAPINFOHEADER biSize={bi_size}, expected 40")
    if bi_width != 1:
        issues.append(f"CUR BITMAPINFOHEADER biWidth={bi_width}, expected 1")
    if bi_height != 2:
        issues.append(f"CUR BITMAPINFOHEADER biHeight={bi_height}, expected 2 (XOR+AND)")
    if bi_planes != 1:
        issues.append(f"CUR BITMAPINFOHEADER biPlanes={bi_planes}, expected 1")
    if bi_bit_count != 32:
        issues.append(f"CUR BITMAPINFOHEADER biBitCount={bi_bit_count}, expected 32")
    if bi_compression != 0:
        issues.append(f"CUR BITMAPINFOHEADER biCompression={bi_compression}, expected 0")

    xor_offset = image_offset + 40
    and_offset = xor_offset + 4
    if len(data) < and_offset + 4:
        issues.append("CUR payload truncated before AND mask")
        return issues

    xor_pixel = data[xor_offset : xor_offset + 4]
    and_mask = data[and_offset : and_offset + 4]
    if xor_pixel != b"\x00\x00\x00\x00":
        issues.append(f"CUR XOR pixel={xor_pixel.hex()}, expected 00000000")
    if (and_mask[0] & 0x80) == 0:
        issues.append(f"CUR AND mask={and_mask.hex()}, transparency bit (0x80) not set")

    return issues


def check_manifest_and_bats() -> List[str]:
    issues: List[str] = []

    # 1. XML Manifest
    manifest_path = os.path.join(SRC_DIR, "app.manifest")
    if not os.path.isfile(manifest_path):
        issues.append("Missing src/app.manifest")
    else:
        try:
            tree = ET.parse(manifest_path)
            root = tree.getroot()
            all_text_by_tag: Dict[str, List[str]] = {}
            found_as_invoker = False
            for elem in root.iter():
                local = elem.tag.split("}")[-1]
                if elem.text and elem.text.strip():
                    all_text_by_tag.setdefault(local, []).append(elem.text.strip())
                if local == "requestedExecutionLevel":
                    if elem.attrib.get("level") == "asInvoker":
                        found_as_invoker = True

            dpi_awareness_vals = all_text_by_tag.get("dpiAwareness", [])
            if not any("PerMonitorV2" in v for v in dpi_awareness_vals):
                issues.append("src/app.manifest: Missing 'PerMonitorV2' in <dpiAwareness>")

            dpi_aware_vals = all_text_by_tag.get("dpiAware", [])
            if not any("true/pm" in v.lower() for v in dpi_aware_vals):
                issues.append("src/app.manifest: Missing 'true/pm' in <dpiAware>")

            if not found_as_invoker:
                issues.append("src/app.manifest: Missing <requestedExecutionLevel level=\"asInvoker\" ... />")
        except ET.ParseError as exc:
            issues.append(f"src/app.manifest: Invalid XML: {exc}")

    # 2. Batch files
    for bat_name in ("MonitorBlackout.bat", "Build.bat"):
        bat_path = os.path.join(PROJECT_ROOT, bat_name)
        if not os.path.isfile(bat_path):
            issues.append(f"Missing {bat_name}")
            continue
        content = read_text(bat_path)
        required_flags = [
            "/target:winexe",
            "/win32manifest:",
            "/r:System.dll",
            "/r:System.Drawing.dll",
            "/r:System.Windows.Forms.dll",
            r"Framework64\v4.0.30319\csc.exe",
            r"Framework\v4.0.30319\csc.exe",
        ]
        for flag in required_flags:
            if flag not in content:
                issues.append(f"{bat_name}: Missing '{flag}'")

        # Ensure every %~dp0 usage is inside double quotes so spaces in directory path work
        for lineno, line in enumerate(content.splitlines(), start=1):
            stripped = line.strip()
            if stripped.startswith("::") or stripped.lower().startswith("rem "):
                continue
            if "%~dp0" in line:
                # Find all %~dp0 occurrences and ensure they sit inside an odd number of quotes before them
                idx = 0
                while True:
                    pos = line.find("%~dp0", idx)
                    if pos == -1:
                        break
                    # Exception: `/win32manifest:"%~dp0..."` or `/out:"%~dp0..."` -> quote starts after `:`
                    before = line[:pos]
                    if before.count('"') % 2 == 0:
                        issues.append(
                            f"{bat_name}:{lineno}: Unquoted %~dp0 path (breaks with spaces in folder name): {stripped}"
                        )
                    idx = pos + 5

        if bat_name == "MonitorBlackout.bat":
            if "MonitorBlackout.exe" not in content:
                issues.append("MonitorBlackout.bat: Missing MonitorBlackout.exe launch")
            if not re.search(r'start\s+""\s+"%~dp0MonitorBlackout\.exe"', content, re.IGNORECASE):
                issues.append('MonitorBlackout.bat: Should launch via start "" "%~dp0MonitorBlackout.exe" %*')

    return issues


# ---------------------------------------------------------------------------
# Linter Self-Tests (verify zero false positives and zero missed C# 6+ syntax)
# ---------------------------------------------------------------------------

class LinterSelfTests(unittest.TestCase):
    def test_valid_csharp_5_has_zero_issues(self) -> None:
        valid_cs5 = r'''
using System;
using System.Collections.Generic;

namespace MonitorBlackout
{
    public sealed class Sample
    {
        private readonly Func<int, int> _fn = x => x + 1;
        private int?[] _nullableArr = new int?[2];
        private string _verbatim = @"hello ""$notInterp"" => ?. ?[ nameof(x) ]";
        // comment with $"interp" and => and ?.
        /* block comment
           public int X => 1;
        */
        public int Prop { get; private set; }
        public Sample(int v) { Prop = v; }
        public static bool TryGet(string s, out int value)
        {
            value = 0;
            if (s is string)
            {
                return int.TryParse(s, out value);
            }
            Func<int, int> g = (a) => a * 2;
            switch (value)
            {
                case 0: return true;
                default: return false;
            }
        }
    }
}
'''
        issues = lint_csharp_5(valid_cs5, "ValidTest.cs")
        self.assertEqual(issues, [], f"Unexpected linter issues on valid C# 5: {issues}")

    def test_catches_all_forbidden_csharp_6_plus_constructs(self) -> None:
        bad_cases = [
            ('interp', 'class C { string s = $"hi {1}"; }'),
            ('verbatim_interp', 'class C { string s = $@"hi {1}"; }'),
            ('expr_method', 'class C { int F(int x) => x + 1; }'),
            ('expr_prop', 'class C { int P => 1; }'),
            ('expr_accessor', 'class C { int _x; int P { get => _x; } }'),
            ('null_cond_dot', 'class C { void F(string s) { int? n = s?.Length; } }'),
            ('null_cond_idx', 'class C { void F(int[] a) { int? n = a?[0]; } }'),
            ('null_assign', 'class C { void F(string s) { s ??= "a"; } }'),
            ('nameof', 'class C { void F(int x) { string n = nameof(x); } }'),
            ('using_static', 'using static System.Math;\nclass C {}'),
            ('out_var', 'class C { void F(string s) { int.TryParse(s, out var x); } }'),
            ('out_inline_type', 'class C { void F(string s) { int.TryParse(s, out int x); } }'),
            ('auto_prop_init', 'class C { public int P { get; set; } = 5; }'),
            ('target_new', 'class C { object o = new(); }'),
            ('pattern_match', 'class C { void F(object o) { if (o is string s) {} } }'),
            ('switch_expr', 'class C { int F(int x) { return x switch { _ => 0 }; } }'),
            ('digit_sep', 'class C { int x = 1_000; }'),
            ('sys_text_json', 'using System.Text.Json;\nclass C {}'),
        ]
        for label, code in bad_cases:
            issues = lint_csharp_5(code, f"{label}.cs")
            self.assertTrue(len(issues) >= 1, f"Linter missed forbidden construct: {label}")


def main() -> int:
    self_test_only = "--self-test" in sys.argv

    print("=== 1. Running Linter Self-Tests & 27 Schedule/Config Unit Tests ===")
    suite = unittest.TestSuite()
    suite.addTests(unittest.defaultTestLoader.loadTestsFromTestCase(LinterSelfTests))
    suite.addTests(unittest.defaultTestLoader.loadTestsFromTestCase(ScheduleAndConfigUnitTests))
    runner = unittest.TextTestRunner(verbosity=2)
    unit_result = runner.run(suite)

    if self_test_only:
        return 0 if unit_result.wasSuccessful() else 1

    print("\n=== 2. Checking Project Files, Strict C# 5.0 Rules, Contracts, .cur, Manifest & Batch Files ===")
    all_issues: List[str] = []
    all_issues.extend(check_files_exist())

    cs_issues, sources = check_all_csharp_files()
    all_issues.extend(cs_issues)
    all_issues.extend(check_contracts(sources))
    all_issues.extend(check_cursor_binary(sources))
    all_issues.extend(check_manifest_and_bats())

    if all_issues:
        print(f"\nFAILED with {len(all_issues)} issue(s):")
        for err in all_issues:
            print(f"  - {err}")
        return 1

    if not unit_result.wasSuccessful():
        print("\nFAILED unit tests.")
        return 1

    print(f"\nALL CHECKS PASSED ({unit_result.testsRun} unit tests + strict C# 5.0 + contract + .cur + manifest + .bat checks).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
