"""Offline local bridge used for the Mac build check."""
import http.server
import json
import ssl

class Bridge(http.server.BaseHTTPRequestHandler):
    def answer(self, data):
        self.send_response(200)
        self.end_headers()
        self.wfile.write(json.dumps(data).encode())

    def do_POST(self):
        self.rfile.read(int(self.headers['Content-Length']))
        assert self.path == '/api'
        self.answer([{'success': {'username': 'test-key'}}])

    def do_GET(self):
        assert self.headers['hue-application-key'] == 'test-key'
        zone = {'type':'zone', 'id':'zone', 'metadata':{'name':'House'},
                'children':[{'rid':str(i)} for i in range(45)],
                'services':[{'rid':'test-group','rtype':'grouped_light'}]}
        rows = [zone, {'id':'test-group','owner':{'rid':'zone'}}]
        for i in range(45):
            owner = {'rid':f'device-{i}'}
            rows.append({'type':'light','id':str(i),'owner':owner})
            rows.append({'type':'zigbee_connectivity','owner':owner,'status':'connected' if i else 'disconnected'})
        self.answer({'data':rows,'errors':[]})

    def do_PUT(self):
        assert self.path == '/clip/v2/resource/grouped_light/test-group'
        assert self.headers['hue-application-key'] == 'test-key'
        body=json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        if body['on']['on']:
            assert body['color_temperature']['mirek']==500 and body['dynamics']['duration']==5000
        else:
            assert body['dynamics']['duration']==0
        self.answer({'data':[{'rid':'test-group'}],'errors':[]})

server=http.server.ThreadingHTTPServer(('127.0.0.1',18443),Bridge)
ctx=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
ctx.load_cert_chain('build/test.pem','build/key.pem')
server.socket=ctx.wrap_socket(server.socket,server_side=True)
server.serve_forever()
