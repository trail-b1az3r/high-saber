import email, email.policy, http.server, json, shutil, sys, tempfile, threading, unittest
from pathlib import Path
from unittest import mock
sys.path.insert(0, str(Path(__file__).parent))
import mailhelper

MAIL = {"id": 1, "from": {"name": "Mé, Too", "address": "me@example.com"}, "to": [{"name": "Doe, Jo", "address": "jo@example.org"}], "cc": [], "bcc": [{"name": "", "address": "secret@example.org"}], "subject": "Plåns", "text": "Hi", "html": '<img src="cid:file-aaaaaaaaaaaaaaaa@mail">',
        "messageId": "<new@example.com>", "references": ["<a@x>", "<b@x>"], "files": [{"token": "a" * 64, "name": "a.png", "type": "image/png", "picture": True}, {"token": "b" * 64, "name": "ä.txt", "type": "text/plain", "picture": False}], "picture": "usual"}


class Letters(unittest.TestCase):
    def test_a_letter_has_everything_but_never_bcc(self):
        message = mailhelper.letter(MAIL, [(MAIL["files"][0], b"\x89PNG"), (MAIL["files"][1], b"text")], (b"GIF8", "image/gif"))
        raw = message.as_bytes()
        self.assertNotIn(b"secret", raw)
        self.assertNotIn(b"Bcc", raw)
        self.assertEqual([str(a) for a in message["To"].addresses], ['"Doe, Jo" <jo@example.org>'])
        self.assertEqual((message["In-Reply-To"], message["References"], message["Message-ID"]), ("<b@x>", "<a@x> <b@x>", "<new@example.com>"))
        self.assertEqual([p.get_content_type() for p in message.walk()], ["multipart/mixed", "multipart/alternative", "text/plain", "multipart/related", "text/html", "image/gif", "image/png", "application/octet-stream"])
        self.assertEqual([p.get_filename() for p in message.iter_attachments()], ["ä.txt"])
        self.assertIn(b"Content-ID: <file-aaaaaaaaaaaaaaaa@mail>", raw)

    def test_everybody_gets_it_and_problems_are_told(self):
        said, sent = [], []
        server = mock.MagicMock()
        server.__enter__.return_value = server
        server.send_message.side_effect = lambda message, sender, receivers: sent.append((sender, receivers)) or {}
        config = {"smtp": {"host": "smtp.example", "port": 587, "user": "u", "password": "p"}}
        with mock.patch.object(mailhelper, "ask", lambda c, path, body=None: b"\x89PNG"), mock.patch.object(mailhelper, "report", lambda c, **what: said.append(what)), mock.patch.object(mailhelper.smtplib, "SMTP", return_value=server):
            mailhelper.send_one(config, MAIL)
            self.assertEqual(sent, [("me@example.com", ["jo@example.org", "secret@example.org"])])
            server.starttls.assert_called_once()
            server.login.side_effect = mailhelper.smtplib.SMTPAuthenticationError(535, b"no")
            mailhelper.send_one(config, MAIL)
        self.assertEqual([w["ok"] for w in said], [True, False])
        self.assertIn("login", said[1]["error"])


class Model(unittest.TestCase):
    def test_only_what_is_there_is_private(self):
        answer = {"private": [{"text": "Jane", "kind": "NAME"}, {"text": "Somebody Else", "kind": "NAME"}]}

        class Fake(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                self.rfile.read(int(self.headers["Content-Length"]))
                self.send_response(200); self.end_headers()
                self.wfile.write(json.dumps({"choices": [{"finish_reason": "stop", "message": {"content": json.dumps(answer)}}]}).encode())
            def log_message(self, *_): pass
        server = http.server.HTTPServer(("127.0.0.1", 0), Fake)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        config = {"model": {"address": f"http://127.0.0.1:{server.server_port}/v1"}}
        self.assertEqual(mailhelper.find_private(config, {"name": "Jane", "subject": "x", "text": "y" * 7000}), [{"text": "Jane", "kind": "NAME"}])
        server.shutdown(); server.server_close()

    def test_no_name_is_cut_in_two_between_pieces(self):
        text = "x" * 2995 + " Jane Doe " + "y" * 4000
        self.assertTrue(any("Jane Doe" in p for p in mailhelper.pieces(text)))


class Box:
    """The mailbox as the mail server sees it."""
    def __init__(self, *numbers):
        self.mails, self.gone, self.told = {n: ["inbox", False] for n in numbers}, [], []

    def list(self):
        return {"mails": [[n, *m] for n, m in self.mails.items()], "gone": self.gone}

    def copy(self, n):
        return {"id": n, "own": False, "at": 1_700_000_000_000 + n, "from": {"name": "Jo", "address": "jo@example.org"}, "subject": f"Mail {n}", "text": "Hi", "html": "", "files": []}, [], None

    def tell(self, n, to=None, seen=None, gone=False):
        self.told.append(n)
        if gone:
            del self.mails[n]; self.gone.append(n)
        else:
            self.mails[n] = [to or self.mails[n][0], self.mails[n][1] if seen is None else seen]


class MailServer(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.folder, True)
        self.box, self.server = Box(1, 2, 3), mailhelper.Maildir(self.folder)

    def rounds(self, many=3):
        return [mailhelper.match(self.box, self.server) for _ in range(many)]

    def where(self):
        return {n: [(folder, flags) for folder, _, flags in copies] for n, copies in self.server.look().items()}

    def put(self, n, folder, flags):
        (one,) = self.server.look()[n]
        self.server.change(one, folder, "S" in flags)

    def test_both_sides_get_what_the_other_did(self):
        self.assertEqual(self.rounds(), [3, 0, 0])
        self.put(1, ".Spam", ""); self.put(2, "", "S"); self.box.mails[3] = ["scam", True]
        self.assertEqual(self.rounds(), [3, 0, 0])
        self.assertEqual(self.box.mails, {1: ["spam", False], 2: ["inbox", True], 3: ["scam", True]})
        self.assertEqual(self.where(), {1: [(".Spam", "")], 2: [("", "S")], 3: [(".Scams", "S")]})

    def test_deleting_counts_only_when_it_was_meant(self):
        self.rounds()
        # Away for one look, as when Dovecot moves it just then
        (one,) = self.server.look()[1]
        away = Path(self.folder) / "away"
        one[1].rename(away); self.rounds(1); away.rename(one[1])
        self.assertEqual((self.rounds(), self.box.told), ([0, 0, 0], []))
        one[1].unlink(); self.put(2, ".Trash", "")
        self.rounds()
        self.assertEqual((sorted(self.box.gone), self.where()), ([1, 2], {2: [(".Trash", "")], 3: [("", "")]}))
        # 3 is deleted there by its owner, and 4 only made room for newer ones
        self.box.mails = {4: ["inbox", False]}; self.box.gone.append(3); self.rounds()
        self.box.mails = {}; self.rounds()
        self.assertEqual(sorted(self.where()), [2, 4])

    def test_lost_files_come_again(self):
        self.rounds()
        shutil.rmtree(self.folder)
        self.server = mailhelper.Maildir(self.folder)
        self.assertEqual((self.rounds(), self.box.told, sorted(self.where())), ([3, 0, 0], [], [1, 2, 3]))

    def test_folders_of_a_program_stay_and_the_mailbox_can_take_a_mail_out(self):
        self.rounds(); self.server.make(".Bills"); self.put(1, ".Bills", "S")
        self.rounds()
        self.assertEqual((self.box.mails[1], self.where()[1]), (["inbox", True], [(".Bills", "S")]))
        self.box.mails[1][0] = "scam"; self.rounds()
        self.assertEqual(self.where()[1], [(".Scams", "S")])

    def test_mails_of_the_program_itself_are_left_alone(self):
        (Path(self.folder) / "new" / "9.x.host").write_bytes(b"Subject: Mine\n\nX-HighSaber-Mail: 1\n")
        self.rounds()
        self.assertEqual((sorted(self.where()), (Path(self.folder) / "new" / "9.x.host").exists()), ([1, 2, 3], True))

    def test_odd_mails_become_files_too(self):
        odd = {"id": 7, "own": False, "at": 1, "from": {"name": "A\r\nX-HighSaber-Mail: 9", "address": "not an address"}, "to": [{"name": "", "address": "jö@exämple.org"}, {"address": None}], "replyTo": "\x00", "subject": "a\nBcc: x@y.z \ud83d", "messageId": "no\nid", "references": ["<a@b>", "\x01"],
               "text": "", "html": "<img src='cid:p@x'>\udc00", "files": [], "lost": ["<b>.pdf"]}
        files = [({"token": "a" * 64, "name": "a\n.png", "type": "image/png", "picture": True, "cid": "p@x"}, b"1"), ({"token": "b" * 64, "name": "", "type": "nonsense; x", "picture": False, "cid": ""}, b"2"), ({"token": "c" * 64, "name": "m", "type": "message/rfc822", "picture": False, "cid": "ü"}, b"3")]
        read = email.message_from_bytes(mailhelper.kept(odd, files, None), policy=email.policy.default)
        self.assertEqual((read.get_all("X-HighSaber-Mail"), read["Bcc"], [p.get_payload(decode=True) for p in read.walk() if not p.is_multipart()][-3:]), (["7"], None, [b"1", b"2", b"3"]))
        self.assertIn("&lt;b&gt;.pdf", read.get_body(("html",)).get_content())

    def test_the_password_is_not_in_the_file(self):
        import hashlib
        kind, salt, rounds, mark = mailhelper.scrambled("a secret").removeprefix("{PBKDF2}$").split("$")
        self.assertEqual((kind, mark), ("1", hashlib.pbkdf2_hmac("sha1", b"a secret", salt.encode(), int(rounds)).hex()))


if __name__ == "__main__":
    unittest.main()
