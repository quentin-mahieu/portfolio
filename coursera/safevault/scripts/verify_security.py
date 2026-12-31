#!/usr/bin/env python3
"""Executable security verification harness for SafeVault (standard library only).

The canonical implementation of SafeVault is the ASP.NET Core application under
src/SafeVault.Web (C#, NUnit tests under tests/SafeVault.Tests). This script mirrors
the same security rules in Python so the controls can be exercised on any machine
with Python 3 and no .NET SDK:

  * input validation (allow-list username, strict email, strong password)
  * HTML sanitization and output encoding (XSS)
  * SQL parameterization and LIKE-wildcard escaping (SQL injection)
  * password hashing with PBKDF2-HMAC-SHA256, random salt, constant-time compare
    (the C# application uses bcrypt; both are salted adaptive hashes)
  * HS256 JSON Web Tokens with issuer, audience, expiry and signature checks
  * role-based access control and owner-scoped vault access (IDOR)

Run:  python3 -I scripts/verify_security.py -v
"""

from __future__ import annotations

import base64
import hashlib
import hmac
import html
import json
import re
import secrets
import sqlite3
import tempfile
import time
import unittest
from collections.abc import Iterator
from contextlib import contextmanager
from dataclasses import dataclass
from pathlib import Path

# ---------------------------------------------------------------------------
# Input validation (mirror of Security/InputValidator.cs)
# ---------------------------------------------------------------------------

MIN_USERNAME_LENGTH = 3
MAX_USERNAME_LENGTH = 32
MAX_EMAIL_LENGTH = 254
MAX_TITLE_LENGTH = 120
MAX_CONTENT_LENGTH = 2000
MIN_PASSWORD_LENGTH = 12

USERNAME_PATTERN = re.compile(r"^[A-Za-z0-9._-]+$")
EMAIL_PATTERN = re.compile(r"^[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$")


def validate_username(username: str | None) -> str | None:
    """Return the normalized username, or None when it is not acceptable."""
    if username is None or not username.strip():
        return None
    candidate = username.strip()
    if not MIN_USERNAME_LENGTH <= len(candidate) <= MAX_USERNAME_LENGTH:
        return None
    if not USERNAME_PATTERN.match(candidate):
        return None
    return candidate


def validate_email(email: str | None) -> str | None:
    if email is None or not email.strip():
        return None
    candidate = email.strip()
    if len(candidate) > MAX_EMAIL_LENGTH or any(ch.isspace() for ch in candidate):
        return None
    if not EMAIL_PATTERN.match(candidate):
        return None
    local_part, domain = candidate.rsplit("@", 1)
    if not local_part or not domain or domain.startswith(".") or domain.endswith("."):
        return None
    return candidate


def is_strong_password(password: str | None) -> bool:
    if password is None or not (MIN_PASSWORD_LENGTH <= len(password) <= 128):
        return False
    if any(ord(ch) < 32 or ord(ch) == 127 for ch in password):
        return False
    return (
        any(ch.isupper() for ch in password)
        and any(ch.islower() for ch in password)
        and any(ch.isdigit() for ch in password)
        and any(not ch.isalnum() for ch in password)
    )


def _strip_one_pass(text: str) -> str:
    kept: list[str] = []
    inside_tag = False
    for ch in text:
        if ch == "<":
            inside_tag = True
            continue
        if ch == ">":
            inside_tag = False
            continue
        if not inside_tag:
            kept.append(ch)
    return "".join(kept)


def sanitize_free_text(value: str | None) -> str:
    """Strip tags to a fixed point and drop control characters except newlines/tabs."""
    if not value:
        return ""
    current = value
    while True:
        next_pass = _strip_one_pass(current)
        if next_pass == current:
            break
        current = next_pass
    cleaned = "".join(ch for ch in current if ord(ch) >= 32 or ch in "\n\r\t")
    return cleaned.strip()


def encode_for_html(value: str | None) -> str:
    return html.escape(value or "", quote=True)


# ---------------------------------------------------------------------------
# Password hashing (mirror of Security/PasswordHasher.cs, PBKDF2 instead of bcrypt)
# ---------------------------------------------------------------------------

PBKDF2_ITERATIONS = 600_000


def hash_password(password: str) -> str:
    if not password:
        raise ValueError("password must not be empty")
    salt = secrets.token_bytes(16)
    derived = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, PBKDF2_ITERATIONS)
    return f"pbkdf2_sha256${PBKDF2_ITERATIONS}${salt.hex()}${derived.hex()}"


def verify_password(password: str, stored_hash: str) -> bool:
    if not password or not stored_hash:
        return False
    try:
        scheme, iterations, salt_hex, expected_hex = stored_hash.split("$")
        if scheme != "pbkdf2_sha256":
            return False
        derived = hashlib.pbkdf2_hmac(
            "sha256", password.encode("utf-8"), bytes.fromhex(salt_hex), int(iterations)
        )
    except (ValueError, TypeError):
        return False
    return hmac.compare_digest(derived.hex(), expected_hex)


# ---------------------------------------------------------------------------
# JSON Web Tokens (mirror of Security/JwtTokenService.cs)
# ---------------------------------------------------------------------------

MIN_KEY_BYTES = 32
LEEWAY_SECONDS = 30


class TokenError(Exception):
    """Raised when a token is malformed, forged, tampered with, or expired."""


def _b64url_encode(raw: bytes) -> str:
    return base64.urlsafe_b64encode(raw).rstrip(b"=").decode("ascii")


def _b64url_decode(text: str) -> bytes:
    padding = "=" * (-len(text) % 4)
    return base64.urlsafe_b64decode(text + padding)


def _sign(signing_input: bytes, key: bytes) -> str:
    digest = hmac.new(key, signing_input, hashlib.sha256).digest()
    return _b64url_encode(digest)


def create_token(
    user_id: int,
    username: str,
    role: str,
    signing_key: str,
    *,
    issuer: str = "SafeVault",
    audience: str = "SafeVault",
    lifetime_seconds: int = 3600,
    now: float | None = None,
) -> str:
    if len(signing_key.encode("utf-8")) < MIN_KEY_BYTES:
        raise ValueError("JWT signing key must be at least 32 bytes")
    issued_at = int(time.time() if now is None else now)
    header = {"alg": "HS256", "typ": "JWT"}
    payload = {
        "iss": issuer,
        "aud": audience,
        "sub": username,
        "nameid": str(user_id),
        "name": username,
        "role": role,
        "jti": secrets.token_hex(16),
        "nbf": issued_at,
        "iat": issued_at,
        "exp": issued_at + lifetime_seconds,
    }
    head = _b64url_encode(json.dumps(header, separators=(",", ":")).encode("utf-8"))
    body = _b64url_encode(json.dumps(payload, separators=(",", ":")).encode("utf-8"))
    signing_input = f"{head}.{body}".encode("ascii")
    return f"{head}.{body}.{_sign(signing_input, signing_key.encode('utf-8'))}"


def validate_token(token: str, signing_key: str, *, issuer: str = "SafeVault", audience: str = "SafeVault", now: float | None = None) -> dict[str, object]:
    try:
        head, body, signature = token.split(".")
    except ValueError as exc:
        raise TokenError("malformed token") from exc
    signing_input = f"{head}.{body}".encode("ascii")
    expected_signature = _sign(signing_input, signing_key.encode("utf-8"))
    if not hmac.compare_digest(signature, expected_signature):
        raise TokenError("invalid signature")
    try:
        header = json.loads(_b64url_decode(head))
        payload = json.loads(_b64url_decode(body))
    except (ValueError, json.JSONDecodeError) as exc:
        raise TokenError("malformed token") from exc
    if header.get("alg") != "HS256":
        raise TokenError("unexpected algorithm")
    if payload.get("iss") != issuer or payload.get("aud") != audience:
        raise TokenError("invalid issuer or audience")
    current = time.time() if now is None else now
    if not isinstance(payload.get("exp"), (int, float)) or payload["exp"] + LEEWAY_SECONDS < current:
        raise TokenError("token expired")
    if isinstance(payload.get("nbf"), (int, float)) and payload["nbf"] - LEEWAY_SECONDS > current:
        raise TokenError("token not yet valid")
    return payload


# ---------------------------------------------------------------------------
# Database (mirror of Data/Database.cs and the two repositories)
# ---------------------------------------------------------------------------

SCHEMA = """
CREATE TABLE IF NOT EXISTS Users (
    UserID       INTEGER PRIMARY KEY AUTOINCREMENT,
    Username     TEXT NOT NULL UNIQUE COLLATE NOCASE,
    Email        TEXT NOT NULL UNIQUE COLLATE NOCASE,
    PasswordHash TEXT NOT NULL,
    Role         TEXT NOT NULL DEFAULT 'User' CHECK (Role IN ('User', 'Admin')),
    CreatedAt    TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS VaultRecords (
    RecordID  INTEGER PRIMARY KEY AUTOINCREMENT,
    OwnerID   INTEGER NOT NULL REFERENCES Users(UserID) ON DELETE CASCADE,
    Title     TEXT NOT NULL,
    Content   TEXT NOT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_VaultRecords_OwnerID ON VaultRecords(OwnerID);
"""


@dataclass(frozen=True)
class User:
    user_id: int
    username: str
    email: str
    password_hash: str
    role: str


class Database:
    def __init__(self, path: str) -> None:
        self._path = path
        with self._connect() as connection:
            connection.executescript(SCHEMA)

    @contextmanager
    def _connect(self) -> Iterator[sqlite3.Connection]:
        connection = sqlite3.connect(self._path)
        try:
            connection.execute("PRAGMA foreign_keys = ON;")
            yield connection
            connection.commit()
        finally:
            connection.close()

    # --- Users -------------------------------------------------------------

    def find_by_username(self, username: str) -> User | None:
        return self._find_user("WHERE Username = ? LIMIT 1", (username,))

    def find_by_email(self, email: str) -> User | None:
        return self._find_user("WHERE Email = ? LIMIT 1", (email,))

    def find_by_login(self, login: str) -> User | None:
        return self._find_user("WHERE Username = ? OR Email = ? LIMIT 1", (login, login))

    def find_by_id(self, user_id: int) -> User | None:
        return self._find_user("WHERE UserID = ? LIMIT 1", (user_id,))

    def _find_user(self, where_clause: str, parameters: tuple[object, ...]) -> User | None:
        with self._connect() as connection:
            row = connection.execute(
                "SELECT UserID, Username, Email, PasswordHash, Role FROM Users " + where_clause,
                parameters,
            ).fetchone()
        return User(*row) if row else None

    def insert_user(self, username: str, email: str, password_hash: str, role: str) -> int:
        with self._connect() as connection:
            cursor = connection.execute(
                "INSERT INTO Users (Username, Email, PasswordHash, Role, CreatedAt) VALUES (?, ?, ?, ?, ?)",
                (username, email, password_hash, role, "2026-01-01T00:00:00Z"),
            )
            return int(cursor.lastrowid)

    def count_users(self) -> int:
        with self._connect() as connection:
            return int(connection.execute("SELECT COUNT(*) FROM Users").fetchone()[0])

    def list_users(self) -> list[User]:
        with self._connect() as connection:
            rows = connection.execute(
                "SELECT UserID, Username, Email, PasswordHash, Role FROM Users ORDER BY UserID"
            ).fetchall()
        return [User(*row) for row in rows]

    def update_role(self, user_id: int, role: str) -> bool:
        with self._connect() as connection:
            cursor = connection.execute("UPDATE Users SET Role = ? WHERE UserID = ?", (role, user_id))
            return cursor.rowcount == 1

    # --- Vault records (all owner-scoped) -----------------------------------

    def insert_record(self, owner_id: int, title: str, content: str) -> int:
        with self._connect() as connection:
            cursor = connection.execute(
                "INSERT INTO VaultRecords (OwnerID, Title, Content, CreatedAt) VALUES (?, ?, ?, ?)",
                (owner_id, title, content, "2026-01-01T00:00:00Z"),
            )
            return int(cursor.lastrowid)

    def list_for_owner(self, owner_id: int) -> list[tuple[int, int, str, str]]:
        with self._connect() as connection:
            return connection.execute(
                "SELECT RecordID, OwnerID, Title, Content FROM VaultRecords WHERE OwnerID = ? ORDER BY RecordID DESC",
                (owner_id,),
            ).fetchall()

    def find_for_owner(self, record_id: int, owner_id: int) -> tuple[int, int, str, str] | None:
        with self._connect() as connection:
            return connection.execute(
                "SELECT RecordID, OwnerID, Title, Content FROM VaultRecords WHERE RecordID = ? AND OwnerID = ? LIMIT 1",
                (record_id, owner_id),
            ).fetchone()

    def search_for_owner(self, owner_id: int, term: str) -> list[tuple[int, int, str, str]]:
        escaped = term.replace("!", "!!").replace("%", "!%").replace("_", "!_")
        with self._connect() as connection:
            return connection.execute(
                "SELECT RecordID, OwnerID, Title, Content FROM VaultRecords "
                "WHERE OwnerID = ? AND (Title LIKE ? ESCAPE '!' OR Content LIKE ? ESCAPE '!') ORDER BY RecordID DESC",
                (owner_id, f"%{escaped}%", f"%{escaped}%"),
            ).fetchall()


# ---------------------------------------------------------------------------
# Roles (mirror of Security/Roles.cs)
# ---------------------------------------------------------------------------

ADMIN = "Admin"
USER = "User"
ALL_ROLES = (ADMIN, USER)


def is_in_role(role: str | None, required_role: str) -> bool:
    return bool(role) and role == required_role


def can_access_admin_dashboard(role: str | None) -> bool:
    return is_in_role(role, ADMIN)


def can_change_roles(role: str | None) -> bool:
    return is_in_role(role, ADMIN)


def can_read_record(role: str | None, caller_user_id: int, record_owner_id: int) -> bool:
    return is_in_role(role, ADMIN) or (role == USER and caller_user_id == record_owner_id)


# ---------------------------------------------------------------------------
# Auth service (mirror of Services/AuthService.cs) and vault preview
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class AuthResult:
    succeeded: bool
    error: str | None = None
    user: User | None = None
    token: str | None = None
    role: str | None = None


class AuthService:
    def __init__(self, database: Database, signing_key: str) -> None:
        self._db = database
        self._signing_key = signing_key
        self._dummy_hash = hash_password(secrets.token_hex(16))

    def register(self, username: str | None, email: str | None, password: str | None) -> AuthResult:
        clean_username = validate_username(username)
        if clean_username is None:
            return AuthResult(False, "Username is invalid.")
        clean_email = validate_email(email)
        if clean_email is None:
            return AuthResult(False, "A valid email address is required.")
        if not is_strong_password(password):
            return AuthResult(False, "Password is not strong enough.")
        if self._db.find_by_username(clean_username) is not None:
            return AuthResult(False, "Username is already taken.")
        if self._db.find_by_email(clean_email) is not None:
            return AuthResult(False, "Email is already registered.")
        user_id = self._db.insert_user(clean_username, clean_email, hash_password(password or ""), USER)
        user = self._db.find_by_id(user_id)
        return AuthResult(True, user=user) if user else AuthResult(False, "The account could not be created.")

    def login(self, username_or_email: str | None, password: str | None) -> AuthResult:
        if not username_or_email or not username_or_email.strip() or not password:
            return AuthResult(False, "Invalid username or password.")
        user = self._db.find_by_login(username_or_email.strip())
        hash_to_check = user.password_hash if user else self._dummy_hash
        password_valid = verify_password(password, hash_to_check)
        if user is None or not password_valid:
            return AuthResult(False, "Invalid username or password.")
        token = create_token(user.user_id, user.username, user.role, self._signing_key)
        return AuthResult(True, user=user, token=token, role=user.role)


def render_preview(title: str, content: str) -> str:
    """Mirror of VaultController.Preview: encode title and content before embedding in HTML."""
    safe_title = encode_for_html(title)
    safe_content = encode_for_html(content).replace("\n", "<br>")
    return (
        "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">"
        f"<title>{safe_title}</title></head>"
        f"<body><h1>{safe_title}</h1><div class=\"record-content\">{safe_content}</div></body></html>"
    )


TEST_SIGNING_KEY = "test-only-signing-key-that-is-longer-than-32-bytes"
STRONG_PASSWORD = "Correct-Horse-7-Battery"


# ---------------------------------------------------------------------------
# Tests
# ---------------------------------------------------------------------------

class InputValidationTests(unittest.TestCase):
    def test_valid_usernames_are_accepted(self) -> None:
        for username in ("alice", "alice.smith", "alice_smith-01", "  alice  "):
            with self.subTest(username=username):
                self.assertEqual(validate_username(username), username.strip())

    def test_invalid_usernames_are_rejected(self) -> None:
        for username in ("", "   ", None, "ab", "alice smith", "alice@example.com", "alice;", "<b>x</b>", "a" * 33):
            with self.subTest(username=username):
                self.assertIsNone(validate_username(username))

    def test_sql_injection_payloads_are_rejected_as_usernames(self) -> None:
        for payload in ("admin' --", "admin' OR '1'='1", "' OR 1=1 --", "'; DROP TABLE Users; --", "1; DELETE FROM Users"):
            with self.subTest(payload=payload):
                self.assertIsNone(validate_username(payload))

    def test_xss_payloads_are_rejected_as_usernames(self) -> None:
        for payload in ("<script>alert('xss')</script>", "<img src=x onerror=alert(1)>"):
            with self.subTest(payload=payload):
                self.assertIsNone(validate_username(payload))

    def test_valid_emails_are_accepted(self) -> None:
        for email in ("user@example.com", "user.name+tag@sub.example.org"):
            with self.subTest(email=email):
                self.assertEqual(validate_email(email), email)

    def test_invalid_emails_are_rejected(self) -> None:
        for email in (
            "",
            "plainaddress",
            "user@",
            "@example.com",
            "user@localhost",
            "user@example.com\r\nBcc: other@example.com",
            "Name <user@example.com>",
            "user@example.com; DROP TABLE Users",
            "<script>alert(1)</script>@example.com",
        ):
            with self.subTest(email=email):
                self.assertIsNone(validate_email(email))

    def test_weak_passwords_are_rejected(self) -> None:
        for password in ("Short1!aB", "allsymbols1!", "NoDigitsHere!!Aa", "nouppercase1!aa", "NOLOWERCASE1!AA", None):
            with self.subTest(password=password):
                self.assertFalse(is_strong_password(password))

    def test_strong_password_is_accepted(self) -> None:
        self.assertTrue(is_strong_password(STRONG_PASSWORD))


class XssTests(unittest.TestCase):
    def test_tags_are_removed_by_sanitization(self) -> None:
        for payload in (
            "<script>alert('xss')</script>",
            "<SCRIPT SRC=//evil.example/xss.js></SCRIPT>",
            "<img src=x onerror=alert('xss')>",
            "<svg/onload=alert(1)>",
            '<iframe src="javascript:alert(1)"></iframe>',
        ):
            with self.subTest(payload=payload):
                sanitized = sanitize_free_text(payload)
                self.assertNotIn("<", sanitized)
                self.assertNotIn(">", sanitized)

    def test_nested_payload_cannot_reassemble_a_tag(self) -> None:
        sanitized = sanitize_free_text("<scr<script>ipt>alert(1)</script>")
        self.assertNotIn("<script", sanitized)
        self.assertNotIn("<", sanitized)

    def test_sanitization_keeps_plain_text_around_tags(self) -> None:
        self.assertEqual(sanitize_free_text("<b>Hello</b> <script>alert(1)</script>world"), "Hello alert(1)world")

    def test_control_characters_are_removed_but_newlines_kept(self) -> None:
        self.assertEqual(sanitize_free_text("line1\nline2\x00\x07"), "line1\nline2")

    def test_output_encoding_neutralizes_markup(self) -> None:
        encoded = encode_for_html('<script>alert("xss")</script>')
        self.assertEqual(encoded, "&lt;script&gt;alert(&quot;xss&quot;)&lt;/script&gt;")
        self.assertNotIn("<script", encoded)

    def test_preview_encodes_stored_markup(self) -> None:
        raw_title = "<img src=x onerror=alert(1)>Title"
        raw_content = "<script>alert('stored')</script>Body\nline2"
        title = sanitize_free_text(raw_title)
        content = sanitize_free_text(raw_content)
        page = render_preview(title, content)
        self.assertNotIn("<script", page)
        self.assertNotIn("<img", page)
        self.assertIn("Body<br>line2", page)


class SqlInjectionTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="safevault-sqli-")
        self.db = Database(str(Path(self._tmp.name) / "test.db"))
        self.auth = AuthService(self.db, TEST_SIGNING_KEY)
        self.assertTrue(self.auth.register("alice", "alice@example.com", STRONG_PASSWORD).succeeded)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def test_user_lookup_treats_payloads_as_data(self) -> None:
        for payload in ("admin' OR '1'='1", "admin' --", "' OR 1=1 --", "'; DROP TABLE Users; --", '" OR ""="'):
            with self.subTest(payload=payload):
                self.assertIsNone(self.db.find_by_username(payload))
                self.assertIsNone(self.db.find_by_login(payload))
                self.assertIsNone(self.db.find_by_email(payload))

    def test_drop_table_payload_is_stored_literally_not_executed(self) -> None:
        payload = "bob'; DROP TABLE Users; --"
        self.db.insert_user(payload, "bob@example.com", "hash", USER)
        self.assertEqual(self.db.count_users(), 2)
        stored = self.db.find_by_username(payload)
        self.assertIsNotNone(stored)
        assert stored is not None
        self.assertEqual(stored.username, payload)

    def test_login_with_sql_injection_payload_fails(self) -> None:
        self.assertFalse(self.auth.login("alice' --", "anything-wrong-1!").succeeded)
        bypass = self.auth.login("' OR '1'='1", "' OR '1'='1")
        self.assertFalse(bypass.succeeded)
        self.assertIsNone(bypass.token)

    def test_registration_rejects_sql_injection_payload_in_username(self) -> None:
        result = self.auth.register("alice'; DROP TABLE Users; --", "mallory@example.com", STRONG_PASSWORD)
        self.assertFalse(result.succeeded)
        self.assertEqual(self.db.count_users(), 1)

    def test_vault_search_escapes_like_wildcards_and_binds_payloads(self) -> None:
        alice = self.db.find_by_username("alice")
        assert alice is not None
        self.db.insert_record(alice.user_id, "Bank account", "IBAN and PIN")
        self.db.insert_record(alice.user_id, "Email recovery", "Backup codes")
        self.assertEqual(len(self.db.search_for_owner(alice.user_id, "%")), 0)
        self.assertEqual(len(self.db.search_for_owner(alice.user_id, "_")), 0)
        self.assertEqual(len(self.db.search_for_owner(alice.user_id, "x' OR '1'='1")), 0)
        self.assertEqual(len(self.db.search_for_owner(alice.user_id, "Bank")), 1)


class AuthenticationTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="safevault-auth-")
        self.db = Database(str(Path(self._tmp.name) / "test.db"))
        self.auth = AuthService(self.db, TEST_SIGNING_KEY)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def test_register_then_login_succeeds(self) -> None:
        registered = self.auth.register("alice", "alice@example.com", STRONG_PASSWORD)
        self.assertTrue(registered.succeeded)
        assert registered.user is not None
        self.assertEqual(registered.user.role, USER)

        login = self.auth.login("alice", STRONG_PASSWORD)
        self.assertTrue(login.succeeded)
        self.assertIsNotNone(login.token)
        self.assertEqual(login.role, USER)

    def test_login_accepts_email_as_username(self) -> None:
        self.auth.register("alice", "alice@example.com", STRONG_PASSWORD)
        self.assertTrue(self.auth.login("alice@example.com", STRONG_PASSWORD).succeeded)

    def test_login_with_wrong_password_fails(self) -> None:
        self.auth.register("alice", "alice@example.com", STRONG_PASSWORD)
        login = self.auth.login("alice", "Wrong-Password-1!")
        self.assertFalse(login.succeeded)
        self.assertIsNone(login.token)

    def test_unknown_user_gets_same_generic_error(self) -> None:
        self.auth.register("alice", "alice@example.com", STRONG_PASSWORD)
        unknown = self.auth.login("nobody", STRONG_PASSWORD)
        wrong_password = self.auth.login("alice", "Wrong-Password-1!")
        self.assertFalse(unknown.succeeded)
        self.assertEqual(unknown.error, wrong_password.error)
        self.assertEqual(unknown.error, "Invalid username or password.")

    def test_password_is_stored_as_salted_hash_not_plaintext(self) -> None:
        self.auth.register("alice", "alice@example.com", STRONG_PASSWORD)
        stored = self.db.find_by_username("alice")
        assert stored is not None
        self.assertNotEqual(stored.password_hash, STRONG_PASSWORD)
        self.assertNotIn(STRONG_PASSWORD, stored.password_hash)
        self.assertTrue(stored.password_hash.startswith("pbkdf2_sha256$"))
        self.assertTrue(verify_password(STRONG_PASSWORD, stored.password_hash))

    def test_same_password_produces_different_hashes_per_user(self) -> None:
        self.auth.register("alice", "alice@example.com", STRONG_PASSWORD)
        self.auth.register("bob", "bob@example.com", STRONG_PASSWORD)
        alice = self.db.find_by_username("alice")
        bob = self.db.find_by_username("bob")
        assert alice is not None and bob is not None
        self.assertNotEqual(alice.password_hash, bob.password_hash)

    def test_duplicate_username_or_email_is_rejected(self) -> None:
        self.assertTrue(self.auth.register("alice", "alice@example.com", STRONG_PASSWORD).succeeded)
        self.assertFalse(self.auth.register("alice", "other@example.com", STRONG_PASSWORD).succeeded)
        self.assertFalse(self.auth.register("other", "alice@example.com", STRONG_PASSWORD).succeeded)
        self.assertEqual(self.db.count_users(), 1)

    def test_registration_rejects_weak_password_and_bad_input(self) -> None:
        self.assertFalse(self.auth.register("alice", "alice@example.com", "short").succeeded)
        self.assertFalse(self.auth.register("alice", "not-an-email", STRONG_PASSWORD).succeeded)
        self.assertFalse(self.auth.register("<script>", "alice@example.com", STRONG_PASSWORD).succeeded)
        self.assertEqual(self.db.count_users(), 0)

    def test_issued_jwt_validates_and_carries_role_claim(self) -> None:
        self.auth.register("alice", "alice@example.com", STRONG_PASSWORD)
        token = self.auth.login("alice", STRONG_PASSWORD).token
        assert token is not None
        payload = validate_token(token, TEST_SIGNING_KEY)
        self.assertEqual(payload["iss"], "SafeVault")
        self.assertEqual(payload["aud"], "SafeVault")
        self.assertEqual(payload["role"], USER)
        self.assertEqual(payload["sub"], "alice")
        self.assertGreater(payload["exp"], time.time())

    def test_admin_role_travels_in_the_token(self) -> None:
        registered = self.auth.register("root", "root@example.com", STRONG_PASSWORD)
        assert registered.user is not None
        self.assertTrue(self.db.update_role(registered.user.user_id, ADMIN))
        login = self.auth.login("root", STRONG_PASSWORD)
        self.assertEqual(login.role, ADMIN)
        assert login.token is not None
        self.assertEqual(validate_token(login.token, TEST_SIGNING_KEY)["role"], ADMIN)

    def test_token_signed_with_another_key_is_rejected(self) -> None:
        forged = create_token(1, "alice", ADMIN, "another-signing-key-that-is-also-32-bytes-long!")
        with self.assertRaises(TokenError):
            validate_token(forged, TEST_SIGNING_KEY)

    def test_tampered_token_is_rejected(self) -> None:
        token = create_token(1, "alice", USER, TEST_SIGNING_KEY)
        head, body, signature = token.split(".")
        tampered_payload = body[:-2] + ("AA" if not body.endswith("AA") else "BB")
        with self.assertRaises(TokenError):
            validate_token(f"{head}.{tampered_payload}.{signature}", TEST_SIGNING_KEY)

    def test_expired_token_is_rejected(self) -> None:
        expired = create_token(1, "alice", USER, TEST_SIGNING_KEY, lifetime_seconds=60, now=time.time() - 120)
        with self.assertRaises(TokenError):
            validate_token(expired, TEST_SIGNING_KEY)

    def test_short_signing_key_is_refused(self) -> None:
        with self.assertRaises(ValueError):
            create_token(1, "alice", USER, "too-short")

    def test_wrong_issuer_or_audience_is_rejected(self) -> None:
        wrong = create_token(1, "alice", USER, TEST_SIGNING_KEY, issuer="OtherIssuer")
        with self.assertRaises(TokenError):
            validate_token(wrong, TEST_SIGNING_KEY)


class AuthorizationTests(unittest.TestCase):
    def test_admin_dashboard_is_restricted_to_admin(self) -> None:
        self.assertTrue(can_access_admin_dashboard(ADMIN))
        self.assertFalse(can_access_admin_dashboard(USER))
        self.assertFalse(can_access_admin_dashboard(None))
        self.assertFalse(can_access_admin_dashboard(""))
        self.assertFalse(can_access_admin_dashboard("admin"))

    def test_only_admin_can_change_roles(self) -> None:
        self.assertTrue(can_change_roles(ADMIN))
        self.assertFalse(can_change_roles(USER))

    def test_role_check_rejects_unknown_roles(self) -> None:
        for role in ("SuperAdmin", "Admin ", None, ""):
            with self.subTest(role=role):
                self.assertFalse(is_in_role(role, ADMIN))

    def test_record_read_is_owner_scoped_or_admin(self) -> None:
        self.assertTrue(can_read_record(USER, caller_user_id=2, record_owner_id=2))
        self.assertFalse(can_read_record(USER, caller_user_id=2, record_owner_id=3))
        self.assertTrue(can_read_record(ADMIN, caller_user_id=1, record_owner_id=3))
        self.assertFalse(can_read_record(None, caller_user_id=2, record_owner_id=2))

    def test_vault_queries_are_scoped_to_owner_in_database(self) -> None:
        with tempfile.TemporaryDirectory(prefix="safevault-rbac-") as tmp:
            db = Database(str(Path(tmp) / "test.db"))
            alice_id = db.insert_user("alice", "alice@example.com", "hash", USER)
            bob_id = db.insert_user("bob", "bob@example.com", "hash", USER)
            record_id = db.insert_record(alice_id, "Alice secret", "only for alice")
            self.assertIsNone(db.find_for_owner(record_id, bob_id))
            self.assertEqual(db.list_for_owner(bob_id), [])
            self.assertIsNotNone(db.find_for_owner(record_id, alice_id))
            self.assertEqual(len(db.list_for_owner(alice_id)), 1)

    def test_role_update_only_accepts_known_roles(self) -> None:
        with tempfile.TemporaryDirectory(prefix="safevault-role-") as tmp:
            db = Database(str(Path(tmp) / "test.db"))
            user_id = db.insert_user("alice", "alice@example.com", "hash", USER)
            self.assertEqual(tuple(ALL_ROLES), ("Admin", "User"))
            self.assertTrue(db.update_role(user_id, ADMIN))
            with self.assertRaises(sqlite3.IntegrityError):
                db.update_role(user_id, "SuperAdmin")


if __name__ == "__main__":
    unittest.main(verbosity=2)
