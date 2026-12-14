"""Loopback-only fixture API. It never forwards requests to a real provider."""
import base64
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import struct
import time
import zlib
from email import policy
from email.parser import BytesParser

def png(width=320,height=240,tint=0):
    rows = []
    for y in range(height):
        row = bytearray()
        for x in range(width):
            if 100 < x < 220 and 50 < y < 190:
                row.extend([190 + x % 30, 170 + y % 45, 225])
            else:
                row.extend([28+x//8+tint, 28+y//8, 45+x//10])
        rows.append(b'\0'+row)
    def chunk(kind, data):
        return struct.pack('>I',len(data))+kind+data+struct.pack('>I',zlib.crc32(kind+data)&0xffffffff)
    return b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',width,height,8,2,0,0,0))+chunk(b'IDAT',zlib.compress(b''.join(rows)))+chunk(b'IEND',b'')

IMAGE = png()
REFERENCE_A = png(96,64,7)
REFERENCE_B = png(80,120,15)
REQUESTS = []

def check_references(images,prompt,protocol):
    assert images[:3]==[IMAGE,REFERENCE_A,REFERENCE_B], 'Base image or reference bytes/order differ'
    assert len(images)==4, 'The selection mask must remain last'
    if protocol=='gpt':
        assert images[-1].startswith(b'\x89PNG')
    else:
        assert rgb_png_rows(images[-1])==[[255,255,255,0,0,0],[127,127,127,63,63,63]]
    first,second=(7,12) if '@参考图7' in prompt else (1,2)
    assert f'图片2（参考图{first}）对应提示词中的 @参考图{first}' in prompt and f'图片3（参考图{second}）对应提示词中的 @参考图{second}' in prompt and '风格／材质' in prompt and 'use metal' in prompt
    assert '图片1是 Photoshop 待编辑底图，对应提示词中的 @当前画面' in prompt
    assert '与本次请求的图片顺序编号不同' in prompt
    if 'multi-reference test prompt @当前画面 @参考图7 @参考图12' in prompt:
        REQUESTS.append(('current-with-references-'+protocol,True))
    REQUESTS.append(('references-'+protocol,True))

def check_current_base(images,prompt,protocol):
    assert images[0]==IMAGE and len(images)==2, 'Current canvas must be the only content image, with the mask last'
    assert '图片1是 Photoshop 待编辑底图，对应提示词中的 @当前画面' in prompt
    assert '图片2（参考图' not in prompt
    assert 'current-base-only test prompt @当前画面' in prompt
    if protocol=='gpt':
        assert images[-1].startswith(b'\x89PNG')
    else:
        assert rgb_png_rows(images[-1])==[[255,255,255,0,0,0],[127,127,127,63,63,63]]
    REQUESTS.append(('current-base-'+protocol,True))

def check_selection_context(images,prompt,protocol):
    assert images[:3]==[IMAGE,REFERENCE_A,REFERENCE_B], 'The base, full-scene context, and native detail crop must keep their order'
    assert '图片2是本次 Photoshop 整张画布的低分辨率场景定位图' in prompt
    assert '图片3是从图片1选区附近截取并放大的原始局部图' in prompt
    assert '没有任何彩色标记' in prompt and '不得原样保留空白' in prompt
    assert '橙红色' not in prompt
    if protocol in ('gemini','seedream'):
        assert len(images)==4, 'The selection mask must follow both internal context images'
        assert rgb_png_rows(images[-1])==[[255,255,255,0,0,0],[127,127,127,63,63,63]]
    REQUESTS.append(('selection-context-'+protocol,True))

def rgb_png_rows(raw):
    """Decode the tiny RGB selection guide emitted by System.Drawing, using stdlib only."""
    pos=8;compressed=b''
    while pos<len(raw):
        count=struct.unpack('>I',raw[pos:pos+4])[0];kind=raw[pos+4:pos+8];data=raw[pos+8:pos+8+count];pos+=12+count
        if kind==b'IHDR':
            width,height,depth,color,*_=struct.unpack('>IIBBBBB',data)
            assert (width,height,depth,color)==(2,2,8,2)
        if kind==b'IDAT':compressed+=data
    data=zlib.decompress(compressed);rows=[];prior=[0]*6
    for y in range(2):
        filt=data[y*7];row=list(data[y*7+1:y*7+7])
        for x in range(6):
            a=row[x-3] if x>=3 else 0;b=prior[x];c=prior[x-3] if x>=3 else 0
            p=a+b-c;near=min((abs(p-a),a),(abs(p-b),b),(abs(p-c),c),key=lambda v:v[0])[1]
            predictor=[0,a,b,(a+b)//2,near][filt]
            row[x]=(row[x]+predictor)&255
        rows.append(row);prior=row
    return rows

class Handler(BaseHTTPRequestHandler):
    def log_message(self, *_): pass
    def send_json(self, value, status=200):
        raw=json.dumps(value,ensure_ascii=False).encode()
        self.send_response(status);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(raw)));self.end_headers()
        try:self.wfile.write(raw)
        except (BrokenPipeError,ConnectionResetError,ConnectionAbortedError):pass
    def do_GET(self):
        assert self.headers.get('Authorization') is None, 'Secret leaked to image download'
        assert self.headers.get('x-goog-api-key') is None, 'Gemini secret leaked to image download'
        self.send_response(200);self.send_header('Content-Type','image/png');self.send_header('Content-Length',str(len(IMAGE)));self.end_headers();self.wfile.write(IMAGE)
        REQUESTS.append(('download',True))
    def do_POST(self):
        body=self.rfile.read(int(self.headers.get('Content-Length',0)))
        REQUESTS.append(('request',self.path))
        if self.path.startswith('/v1beta/models/'):
            assert self.headers.get('x-goog-api-key')=='test-only-secret'
            assert self.headers.get('Authorization') is None
            assert self.path.endswith(':generateContent') and '/v1/v1beta/' not in self.path
            assert self.headers['Content-Type'].startswith('application/json')
            data=json.loads(body);parts=data['contents'][0]['parts']
            assert 'model' not in data and 'n' not in data and 'prompt' not in data and 'size' not in data
            assert data['generationConfig']['responseModalities']==['TEXT','IMAGE']
            assert data['generationConfig']['temperature']==0.4
            if 'imageConfig' in data['generationConfig']:
                if 'auto-2k test prompt' in parts[0]['text']:
                    assert data['generationConfig']['imageConfig']=={'imageSize':'2K','aspectRatio':'16:9'}
                    REQUESTS.append(('gemini-auto-2k',True))
                else:
                    assert data['generationConfig']['imageConfig']=={'imageSize':'4K','aspectRatio':'4:3'}
                    REQUESTS.append(('gemini-4k',True))
            assert data['contents'][0]['role']=='user' and 'test prompt' in parts[0]['text']
            assert 'raw' not in parts[0]['text']
            images=[p['inlineData'] for p in parts if 'inlineData' in p]
            for image in images: assert image['mimeType']=='image/png' and base64.b64decode(image['data']).startswith(b'\x89PNG')
            if 'multi-reference test prompt' in parts[0]['text']:
                check_references([base64.b64decode(i['data']) for i in images],parts[0]['text'],'gemini')
            elif 'current-base-only test prompt' in parts[0]['text']:
                check_current_base([base64.b64decode(i['data']) for i in images],parts[0]['text'],'gemini')
            elif 'selection-context test prompt' in parts[0]['text']:
                check_selection_context([base64.b64decode(i['data']) for i in images],parts[0]['text'],'gemini')
            elif 'rectangle test prompt' in parts[0]['text']:
                assert len(images)==1 and len(parts)==2 and 'x=[2,8), y=[3,9)' in parts[0]['text']
            elif len(images)==2:
                rows=rgb_png_rows(base64.b64decode(images[-1]['data']))
                assert rows==[[255,255,255,0,0,0],[127,127,127,63,63,63]], rows
                REQUESTS.append(('gemini-mask',True))
            REQUESTS.append(('gemini-native',len(images)))
            if parts[0]['text'].endswith('text-only test prompt'):
                self.send_json({'candidates':[{'finishReason':'STOP','content':{'parts':[{'text':'text without image test-only-secret'}]}}]});return
            if parts[0]['text'].endswith('blocked test prompt'):
                self.send_json({'promptFeedback':{'blockReason':'SAFETY'}});return
            inline_name='inline_data' if parts[0]['text'].endswith('snake test prompt') else 'inlineData'
            self.send_json({'candidates':[{'finishReason':'STOP','content':{'parts':[
                {'thought':True,'inlineData':{'data':'invalid thought image'}},
                {'text':'done'}, {inline_name:{'mimeType':'image/png','data':base64.b64encode(IMAGE).decode()}}
            ]}}]});return
        if self.path.endswith('/slow'):
            time.sleep(1);self.send_json({'data':[]});return
        if self.path.endswith('/unauthorized'):
            self.send_json({'error':{'message':'invalid test-only-secret'}},401);return
        if self.path.endswith('/empty'):
            self.send_json({'task_id':'not-supported'});return
        if self.path.endswith('/chat/completions'):
            data=json.loads(body)
            assert data['model']=='vision-test'
            assert data['messages'][1]['content'][0]['type']=='text'
            if 'multi-reference test prompt' in data['messages'][1]['content'][0]['text']:
                images=[base64.b64decode(p['image_url']['url'].split(',')[1]) for p in data['messages'][1]['content'][1:]]
                assert images==[IMAGE,REFERENCE_A,REFERENCE_B]
                assert '图片1是 Photoshop 待编辑底图，对应提示词中的 @当前画面' in data['messages'][1]['content'][0]['text']
                REQUESTS.append(('references-refine',True))
            if 'current-base-only test prompt' in data['messages'][1]['content'][0]['text']:
                content=data['messages'][1]['content']
                assert '图片1是 Photoshop 待编辑底图，对应提示词中的 @当前画面' in content[0]['text']
                assert [base64.b64decode(p['image_url']['url'].split(',')[1]) for p in content[1:]]==[IMAGE]
                REQUESTS.append(('current-base-refine',True))
            REQUESTS.append(('refine',True))
            self.send_json({'choices':[{'message':{'content':'保持主体结构，根据要求调整光影。'}}]});return
        if self.path.endswith('/images/edits'):
            assert self.headers['Content-Type'].startswith('multipart/form-data')
            assert b'reference-0.png' in body and b'image/png' in body
            count=body.count(b'filename=')
            if b'selection-mask.png' in body:
                assert b'name=mask' in body or b'name="mask"' in body
                count-=1
                REQUESTS.append(('mask',True))
            if count>1: assert b'image[]' in body
            form=BytesParser(policy=policy.default).parsebytes(('Content-Type: '+self.headers['Content-Type']+'\r\nMIME-Version: 1.0\r\n\r\n').encode()+body)
            parts=list(form.iter_parts())
            prompt=next(p.get_payload(decode=True).decode() for p in parts if p.get_param('name',header='content-disposition')=='prompt')
            if 'explicit-resolution test prompt' in prompt:
                fields={p.get_param('name',header='content-disposition'):p.get_payload(decode=True).decode() for p in parts if not p.get_filename()}
                assert fields['model']=='gpt-image-2.5-sunburst' and fields['quality']=='high'
                assert fields['size'] in ['4096x4096','4096x2736','2736x4096']
                assert fields['size'].replace('x',' x ')+' pixels at 4K' in prompt
                REQUESTS.append(('gpt-explicit-size',fields['size']))
            if 'multi-reference test prompt' in prompt:
                check_references([p.get_payload(decode=True) for p in parts if p.get_filename()],prompt,'gpt')
            elif 'current-base-only test prompt' in prompt:
                check_current_base([p.get_payload(decode=True) for p in parts if p.get_filename()],prompt,'gpt')
            elif 'selection-context test prompt' in prompt:
                filenames=[p.get_payload(decode=True) for p in parts if p.get_filename() and p.get_filename()!='selection-mask.png']
                check_selection_context(filenames,prompt,'gpt')
            REQUESTS.append(('edit',count))
        else:
            data=json.loads(body)
            if data['model']=='seedream-5-pro' and 'image' in data:
                assert self.path.endswith('/images/generations')
                assert self.headers.get('Authorization')=='Bearer test-only-secret'
                assert 'mask' not in data and 'n' not in data
                if 'size' in data:
                    assert data['size']=='4K'
                    REQUESTS.append(('seedream-4k',True))
                references=data['image'] if isinstance(data['image'],list) else [data['image']]
                assert references[0].startswith('data:image/png;base64,') and 'test prompt' in data['prompt']
                if 'multi-reference test prompt' in data['prompt']:
                    check_references([base64.b64decode(i.split(',')[1]) for i in references],data['prompt'],'seedream')
                elif 'current-base-only test prompt' in data['prompt']:
                    check_current_base([base64.b64decode(i.split(',')[1]) for i in references],data['prompt'],'seedream')
                elif 'selection-context test prompt' in data['prompt']:
                    check_selection_context([base64.b64decode(i.split(',')[1]) for i in references],data['prompt'],'seedream')
                elif len(references)==2:
                    assert rgb_png_rows(base64.b64decode(references[-1].split(',')[1]))==[[255,255,255,0,0,0],[127,127,127,63,63,63]]
                REQUESTS.append(('seedream-json',len(references)))
                self.send_json({'data':[{'b64_json':base64.b64encode(IMAGE).decode()}]});return
            assert data['model'] in ['image-test','gpt-image-2.5-sunburst','seedream-5-pro'] and data['n']==1
            assert data['prompt']=='test prompt'
            REQUESTS.append(('generation',True))
        if self.path.endswith('/image-url'):
            self.send_json({'data':[{'url':'http://127.0.0.1:%s/image.png'%self.server.server_port}]})
        else:self.send_json({'data':[{'b64_json':base64.b64encode(IMAGE).decode()}]})

if __name__=='__main__':
    server=ThreadingHTTPServer(('127.0.0.1',0),Handler)
    profile=Path(__file__).resolve().parents[1]/'test-results/ui-profile'
    profile.mkdir(parents=True,exist_ok=True)
    (profile/'settings.json').write_text(json.dumps({'baseUrl':'http://127.0.0.1:'+str(server.server_port)+'/v1','imageModel':'image-test','textModel':'vision-test','extra':'{}'}))
    print('LOCAL MOCK API:',server.server_port,flush=True)
    server.serve_forever()
