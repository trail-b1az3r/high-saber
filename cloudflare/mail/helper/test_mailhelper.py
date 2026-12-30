import http.server, json, sys, threading, unittest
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


if __name__ == "__main__":
    unittest.main()
