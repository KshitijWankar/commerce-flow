"""Exercise generated material with strict OpenSSL TLS, without changing host trust."""
import json
import socket
import ssl
import sys
import threading
from pathlib import Path

state, output = map(Path, sys.argv[1:])
server_context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
server_context.minimum_version = ssl.TLSVersion.TLSv1_2
server_context.load_cert_chain(state / 'tls/gateway.crt', state / 'tls/gateway.key')
trusted = ssl.create_default_context(cafile=str(state / 'trust/ca.crt'))
untrusted = ssl.create_default_context()
listener = socket.socket()
listener.bind(('127.0.0.1', 0))
listener.listen(3)
listener.settimeout(5)
port = listener.getsockname()[1]
errors = []
def serve():
    try:
        for _ in range(3):
            raw, _ = listener.accept()
            try:
                with server_context.wrap_socket(raw, server_side=True) as connection:
                    connection.recv(4)
                    connection.sendall(b'OK')
            except ssl.SSLError:
                raw.close()
    except Exception as error:
        errors.append(type(error).__name__)
    finally:
        listener.close()

thread = threading.Thread(target=serve)
thread.start()
results = []
for context, hostname, expected in [(trusted, 'localhost', True), (trusted, 'foreign.example.test', False), (untrusted, 'localhost', False)]:
    try:
        with socket.create_connection(('127.0.0.1', port), timeout=5) as raw:
            with context.wrap_socket(raw, server_hostname=hostname) as connection:
                connection.sendall(b'ping')
                if connection.recv(2) != b'OK': raise RuntimeError('Incomplete TLS roundtrip')
                if not expected: raise RuntimeError('Invalid certificate was accepted')
                results.append({'TrustedNameRoundtrip': True, 'Protocol': connection.version()})
    except ssl.SSLCertVerificationError:
        if expected: raise
        results.append({'InvalidCertificateRejected': True})
thread.join(6)
if thread.is_alive() or errors: raise SystemExit('TLS fixture did not close cleanly')
output.parent.mkdir(parents=True, exist_ok=True)
output.write_text(json.dumps({'Passed': True, 'StrictCertificateValidation': True, 'Cases': results, 'HostTrustStoreModified': False}, indent=2))
