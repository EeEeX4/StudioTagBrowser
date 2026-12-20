"""Start locally with python -I -B manager.py or open from Studio's Tools menu."""
import sys, os, json, threading, webbrowser, secrets, time, contextlib, errno
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
from pathlib import Path
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE))
from core import Store, Engine, preview, require, dump, atomic, vague, is_code
import catalogue, series, category_review

class App:
    def __init__(self,root):
        self.store=Store(root)
        self.engine=Engine(self.store)
        self.token=secrets.token_urlsafe(32)
        self.last=time.monotonic()

    def dispatch(self,path,data):
        e,s=self.engine,self.store
        if path=='status':
            state=e.status()
            folder=s.root/'cache/StudioTagBrowser.AI'
            state['photos']=(folder/'hd-job.xml').exists()
            result=folder/'hd-result.txt'
            if not state['photos'] and result.is_file():
                fields=result.read_text('utf8').split('|')
                if len(fields)==4 and fields[1].isdigit() and fields[2].isdigit():
                    state['lastPhotos']='补图'+('已取消' if fields[3]=='cancel' else '完成')+' · 成功 '+fields[1]+'，跳过 '+fields[2]
            return state
        if path=='list': return s.query(data)
        if path=='categorySelection':return s.query(data,category_selection=True)
        if path=='targets': return s.query(data,ids=True)
        if path=='settings': return e.settings_data
        if path=='packs':
            with s.db() as db:return [list(r) for r in db.execute("select pack,count(*) n from intake join items using(id) where active=1 group by pack order by n desc,pack")]
        if path=='history':
            with s.db() as db:
                return [dict(r) for r in db.execute('select * from batches order by b desc')]
        with e.guard:
            if path=='accessoryRules':
                import accessory_rules
                require(not e.busy,'请先暂停推理')
                return accessory_rules.batch(s,data)
            if path=='category':
                require(not e.busy or data.get('op')=='history','请先暂停推理')
                return category_review.manage(s,data)
            if path=='series':
                require(not e.busy,'请先暂停推理')
                return series.manage(s,data)
            if path=='cancelPhotos':
                (s.root/'cache/StudioTagBrowser.AI/hd-job.xml').unlink(missing_ok=True)
                return {}
            if path=='photos':
                require(not e.busy,'请先暂停推理')
                return dict(count=catalogue.request_hd(s,data['ids'],data.get('survey') is True,data.get('combine') is True))
            if path=='glossary':
                require(not e.busy,'请先暂停推理')
                t=s.row(data['id'])
                require(t['mod'] and t['mod']!='游戏内目录' and not is_code(t['name']) and not catalogue.audio(t) and not catalogue.component(t),'请选择有明确 MOD 来源的普通名称道具')
                file=s.folder/'glossary.json'
                terms=json.loads(file.read_text('utf-8-sig')) if file.exists() else {}
                values=terms.setdefault(t['mod'],{})
                if 'term' in data:
                    word=data['term'].strip()
                    if word:
                        require(not vague([word]),'不能保存占位词')
                        values[t['name']]=s.validate(dict(aliases=[word]))['aliases'][0]
                    else:values.pop(t['name'],None)
                    atomic(file,dump(terms).encode())
                    s.context=None
                return dict(name=t['name'],mod=t['mod'],word=values.get(t['name'],''))
            if path=='pause': e.cancel.set()
            elif path in ('edit','approve','reject','remove','keepLocal','undoLocal'): s.action(path,data['rows'],data.get('edit'))
            elif path=='rollback': s.rollback(int(data['batch']))
            elif path=='publish': s.publish()
            else:
                require(not e.busy,'请先暂停并等待当前请求结束')
                if path=='reload': s.refresh()
                elif path=='start':
                    require(not (s.root/'cache/StudioTagBrowser.AI/hd-job.xml').exists(),'请先完成高清补图，或在工作室工具中取消补图')
                    data['config']['server']=e.settings_data['server']
                    e.start(data)
                elif path=='clear':
                    with s.db() as db: db.execute('delete from queue')
                    e.note='队列已清空'
                else: raise ValueError('未知操作')
        return e.status()

class Handler(BaseHTTPRequestHandler):
    def log_message(self,*args): pass
    def reply(self,body,kind='application/json',code=200):
        self.send_response(code)
        self.send_header('Content-Type',kind)
        self.send_header('Cache-Control','no-store')
        self.send_header('X-Content-Type-Options','nosniff')
        self.send_header('X-Frame-Options','DENY')
        self.send_header('Referrer-Policy','no-referrer')
        self.send_header('Content-Security-Policy',"default-src 'self'; img-src blob:; style-src 'self' 'unsafe-inline'; script-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'")
        self.send_header('Content-Length',str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.headers.get('Host')!=self.server.host: return self.reply(b'',code=403)
        if self.path=='/': self.reply((HERE/'index.html').read_bytes(),'text/html; charset=utf-8')
        elif self.path=='/locale.js': self.reply((HERE/'locale.js').read_bytes(),'text/javascript; charset=utf-8')
        elif self.path=='/app.js': self.reply((HERE/'app.js').read_bytes(),'text/javascript; charset=utf-8')
        else: self.reply(b'',code=404)

    def do_POST(self):
        app=self.server.app
        if (self.headers.get('Host')!=self.server.host or self.headers.get('Origin','http://'+self.server.host)!='http://'+self.server.host or
            not secrets.compare_digest(self.headers.get('X-Session',''),app.token)):
            return self.reply(b'',code=403)
        app.last=time.monotonic()
        try:
            length=int(self.headers['Content-Length'])
            require(0<length<=1024**2,'请求过大')
            data=json.loads(self.rfile.read(length))
            if self.path=='/preview':
                item=app.store.row(data['id'])
                if data.get('combined'):
                    img=catalogue.survey_image(item,app.store.root,True)
                    return self.reply(img[1],img[0]) if img else self.reply(b'',code=404)
                img=catalogue.survey_image(item,app.store.root) or catalogue.hd_image(item,app.store.root)
                if not img or catalogue.quality(img):img=preview(item,app.store.root)
                return self.reply(img[1],img[0]) if img else self.reply(b'',code=404)
            if self.path=='/exit':
                with app.engine.guard:
                    require(not app.engine.busy,'请先暂停任务')
                    self.server.stop=True
                    return self.reply(b'{}')
            result=app.dispatch(self.path.lstrip('/'),data)
            self.reply(dump(result).encode())
        except (ConnectionAbortedError,BrokenPipeError,ConnectionResetError): pass
        except Exception as e:
            message=str(e)[:200] if isinstance(e,ValueError) else '操作失败，请检查文件和权限 · '+type(e).__name__
            self.reply(dump(dict(error=message)).encode(),code=400)

def local_server():
    # Windows may allocate a low port such as 6566, which Chromium refuses to open.
    for attempt in range(16):
        port=49152+secrets.randbelow(16384)
        try:return ThreadingHTTPServer(('127.0.0.1',port),Handler)
        except OSError as exc:
            if attempt==15 or exc.errno not in (errno.EADDRINUSE,errno.EACCES):raise

def serve(root,open_ui=True):
    folder=root/'config/StudioTagAI'
    folder.mkdir(exist_ok=True,parents=True)
    info=folder/'local.session'
    with (folder/'local.lock').open('a+b') as lock:
        import msvcrt
        lock.seek(0)
        try: msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        except OSError:
            for _ in range(30):
                if info.exists():
                    url=info.read_text('ascii')
                    import re
                    if re.fullmatch(r'http://127\.0\.0\.1:\d+/#[-_A-Za-z0-9]+',url):
                        if open_ui: webbrowser.open(url)
                        return
                time.sleep(.2)
            raise RuntimeError('本地管理器正在启动，请稍后重新打开')
        info.unlink(missing_ok=True)
        with local_server() as http:
            app=http.app=App(root)
            http.host='127.0.0.1:'+str(http.server_port)
            http.timeout=1
            http.stop=False
            url='http://'+http.host+'/#'+app.token
            atomic(info,url.encode('ascii'))
            try:
                if open_ui: webbrowser.open(url)
                while not http.stop and (app.engine.busy or time.monotonic()-app.last<900):
                    http.handle_request()
            finally: info.unlink(missing_ok=True)

if __name__=='__main__':
    try: serve(HERE.parent)
    except Exception as e:
        if os.name=='nt':
            import ctypes
            ctypes.windll.user32.MessageBoxW(None,str(e)[:300],'StudioTag AI · 启动失败',16)
        raise
