import json,sys,tempfile,threading,unittest
from pathlib import Path
from http.server import HTTPServer,BaseHTTPRequestHandler
from unittest.mock import patch
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'StudioTagAI'))
import core,catalogue,manager

class Local(BaseHTTPRequestHandler):
    def log_message(self,*a):pass
    def do_POST(self):
        assert self.path=='/v1/chat/completions'
        data=json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        self.server.seen.append((data,self.headers.get('Authorization')))
        if self.server.fail:
            self.send_response(429);self.end_headers();return
        image=isinstance(data['messages'][-1]['content'],list)
        answer=dict(aliases=['木桌'],tags=['家具/桌椅沙发'],confidence=.93 if image else .25,needs_vision=not image)
        out=core.dump(dict(choices=[dict(message=dict(content=core.dump(answer)))])).encode()
        self.send_response(200);self.send_header('Content-Length',str(len(out)));self.end_headers();self.wfile.write(out)

class Test(unittest.TestCase):
    def setUp(self):
        temp=tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root=Path(temp.name)
        folder=root/'cache/StudioTagBrowser.AI'
        folder.mkdir(parents=True)
        (folder/'catalog.xml').write_text('<catalog schema="1"><category>家具/桌椅沙发</category>'+
            ''.join(f'<item key="k" id="k|{n}" name="obj{n}" category="Props" mod="Pack" file="hidden" bundle="path" archive="secret" png=""><tag>私人</tag></item>' for n in (1,2))+'</catalog>','utf8')
        self.s=core.Store(root)
        self.e=core.Engine(self.s)
        self.val=dict(aliases=['桌子'],tags=['家具/桌椅沙发'])
        self.ids=self.s.query(dict(filter='all'),True)
    def rows(self):return self.s.query(dict(filter='all'))['rows']
    def test_batch(self):
        for r in self.rows():self.s.action('edit',[r],self.val)
        rows=self.rows()
        self.assertFalse(self.s.target.exists())
        with self.assertRaises(ValueError):self.s.action('approve',[rows[0],dict(rows[1],rev=-1)])
        self.assertEqual(self.e.status()['counts']['live'],0)
        self.s.action('approve',rows)
        self.assertEqual(self.s.target.read_text('utf8').count('<item '),2)
        self.s.action('edit',self.rows()[:1],dict(aliases=['书桌']))
        self.s.action('approve',self.rows()[:1])
        self.s.action('remove',self.rows()[:1])
        with self.assertRaises(ValueError): self.s.rollback(1)
        self.s.rollback(3)
        self.assertIn('书桌',self.s.target.read_text('utf8'))
        self.s.rollback(2)
        self.assertNotIn('书桌',self.s.target.read_text('utf8'))
        self.s.rollback(1)
        self.assertNotIn('<item ',self.s.target.read_text('utf8'))
        self.assertEqual(self.e.status()['counts']['pending'],2)
    def test_manual(self):
        self.s.action('edit',self.rows()[:1],self.val)
        with self.assertRaises(ValueError):self.e.start(dict(ids=self.ids[:1],config={}))
        with self.assertRaises(ValueError):self.s.action('edit',self.rows()[:1],dict(tags=['管理/常用收藏']))
    def test_codes(self):
        for name in ['BH-12','HMM-01','C100','MiG-29A','F-14A','VF-1AS','089']:
            self.assertTrue(core.is_code(name))
        for name in ['Desk Lamp 2','Cup01','Window 6','Chair 16 AA','Shelf_01','car15']:
            self.assertFalse(core.is_code(name))
        uid=self.ids[0]
        item=self.s.row(uid)
        item['name']='BH-12'
        with self.s.db() as db:
            db.execute('update items set name=?,data=?,search=? where id=?',('BH-12',core.dump(item),'bh-12',uid))
        val=dict(aliases=['人形机器人','BH-12','BH-12机器人'],tags=['家具/桌椅沙发'],confidence=.92)
        with patch('core.call_model',return_value=val):
            state,suggestion,src=self.e.infer(core.DEFAULTS,item)
        self.assertEqual(state,'pending')
        self.assertEqual(suggestion['aliases'],[])
        self.assertEqual(suggestion['keywords'],['人形机器人','机器人'])
        with self.s.db() as db:self.s.put(db,uid,'pending',val,'legacy')
        r=self.s.query(dict(filter='all',q='BH-12'))['rows'][0]
        self.assertTrue(r['code'])
        self.assertEqual(r['suggestion']['keywords'],['人形机器人','机器人'])
        self.s.action('approve',[r])
        xml=self.s.target.read_text('utf8')
        self.assertIn('<keyword>机器人</keyword>',xml)
        self.assertNotIn('<alias>',xml)
        self.s.action('edit',self.rows()[:1],dict(keywords=['机械人偶']))
        self.s.action('approve',self.rows()[:1])
        self.assertIn('机械人偶',self.s.target.read_text('utf8'))
        self.s.rollback(2)
        self.assertIn('人形机器人',self.s.target.read_text('utf8'))

    def test_filter_and_old_snapshot(self):
        self.assertIn('生活杂物/工具',core.Store(self.s.root).tags)
        raw=dict(aliases=[' bad ','木椅',3,'坏/词','椅子','桌子'],tags=['未知','家具/桌椅沙发'],confidence=.95)
        value,unsure=core.proposal(self.s,raw,'chair')
        self.assertFalse(unsure)
        self.assertEqual(value['aliases'],['木椅','椅子'])
        self.assertEqual(value['tags'],['家具/桌椅沙发'])
        with self.assertRaises(ValueError):self.s.validate(raw,'chair')
        raw['tags'].append('生活杂物/工具')
        self.assertTrue(core.proposal(self.s,raw,'chair')[1])

    @patch('core.studio_active',return_value=False)
    def test_conflict_and_think(self,_):
        item=dict(self.s.row(self.ids[0]),name='Tools',tags=['生活杂物/工具'])
        cfg=dict(core.DEFAULTS,mode='api',thinkRetry=True)
        answers=[dict(self.val,confidence=n) for n in (.96,.78,.94)]
        with patch('core.preview',return_value=('image/png',b'fixture')),patch('core.call_model',side_effect=answers) as api:
            state,val,src=self.e.infer(cfg,item)
            self.assertEqual(state,'pending')
            self.assertIn('复判',src)
            self.assertEqual([c.kwargs['thinking'] for c in api.call_args_list],[False,False,True])
        with patch('core.preview',return_value=('image/png',b'fixture')),patch('core.call_model',side_effect=answers) as api:
            state,val,src=self.e.infer(dict(cfg,thinkRetry=False),item)
            self.assertEqual((api.call_count,state),(2,'uncertain'))
        with patch('core.preview',return_value=None),patch('core.call_model',return_value=answers[0]):
            self.assertEqual(self.e.infer(cfg,item)[0],'uncertain')

    def test_terminology(self):
        value=dict(aliases=['错误'],tags=[],reason='')
        core.refine(self.s,dict(name='Torque Wrench 01'),value,False)
        self.assertEqual(value['aliases'],['扭力扳手'])
        self.assertEqual(value['tags'],['生活杂物/工具'])
        value=dict(keywords=['枪械','具体型号'],aliases=[],reason='')
        core.refine(self.s,dict(name='Q-11'),value,False)
        self.assertEqual(value['keywords'],['枪械'])
        self.assertFalse(value['aliases'])

    def test_remote(self):
        for options in [dict(textUrl='http://example.org/v1'),dict(textUrl='https://example.org/v1'),dict(visionUrl='https://example.org/v1')]:
            with self.assertRaises(ValueError):self.e.start(dict(ids=self.ids,config=dict(mode='api',**options)))
        self.assertFalse(self.e.busy)

    def test_context_and_audio(self):
        item=self.s.row(self.ids[0])
        ctx=catalogue.Context(self.s)
        self.assertEqual(len(ctx.enrich(item)['peers']),1)
        self.assertEqual(ctx.enrich(dict(item,archive='different'))['peers'],[])
        with patch('core.call_model',side_effect=AssertionError()):
            for name,category,file,tag in [
                ('line','3DSE/Audio','voice03',catalogue.VOICE),
                ('Ambient3','3DSE/fx','fx',catalogue.AMBIENT),
                ('99','3DSE/HC','99',catalogue.SFX),
                ('SLIDE','Pistol/Parts','gun_slide',catalogue.PART),
                ('Propeller','W/Striker Units','fan',catalogue.VEHICLE)]:
                state,value,src=self.e.infer(core.DEFAULTS,dict(item,name=name,category=category,file=file))
                self.assertEqual(state,'pending')
                self.assertEqual(value['tags'],[tag])
                self.assertTrue(value['aliases'] or value['keywords'])

    def test_survey_queue(self):
        app=manager.App(self.s.root)
        base=self.s.root/'cache/StudioTagBrowser.AI'
        self.assertEqual(app.dispatch('photos',dict(ids=self.ids,survey=True))['count'],2)
        xml=core.ET.parse(base/'hd-job.xml').getroot()
        self.assertEqual(xml.get('layout'),'survey')
        self.assertEqual([i.get('mode')for i in xml],['focus','focus'])
        self.assertEqual([i.get('id')for i in xml],self.ids)
        app.dispatch('cancelPhotos',{})
        self.assertFalse(app.store.target.exists())
    @patch('catalogue.quality',return_value='')
    def test_survey_lookup(self,_):
        t=self.s.row(self.ids[0])
        folder=self.s.root/'cache/StudioTagBrowser.AI/views'/('a'*32)
        folder.mkdir(parents=True)
        img=folder/(self.ids[0]+'.skin.jpg')
        img.write_bytes(b'\xff\xd8data\xff\xd9')
        self.assertEqual(catalogue.survey_image(t,self.s.root),('image/jpeg',img.read_bytes()))
        self.assertIsNone(catalogue.survey_image(self.s.row(self.ids[1]),self.s.root))
        self.assertIsNone(catalogue.hd_image(t,self.s.root))
        img.write_bytes(b'\xff\xd8incomplete')
        self.assertIsNone(catalogue.survey_image(t,self.s.root))
    def test_photo_queue(self):
        app=manager.App(self.s.root)
        self.assertEqual(app.dispatch('photos',dict(ids=self.ids))['count'],2)
        self.assertTrue(app.dispatch('status',{})['photos'])
        with self.assertRaises(ValueError):app.dispatch('photos',dict(ids=self.ids))
        app.dispatch('cancelPhotos',{})
        self.assertFalse(app.dispatch('status',{})['photos'])
        self.assertFalse(app.store.target.exists())

    @patch('core.studio_active',return_value=False)
    def test_hd_when_uncertain(self,_):
        item=self.s.row(self.ids[0])
        answers=[dict(self.val,confidence=n) for n in (.55,.92)]
        with patch('catalogue.hd_image',return_value=('image/jpeg',b'hd')),patch('core.preview',side_effect=AssertionError()),patch('core.call_model',side_effect=answers) as api:
            state,val,src=self.e.infer(core.DEFAULTS,item)
            self.assertEqual(state,'pending')
            self.assertIn('高清',src)
            self.assertEqual(api.call_args.args[3][1],b'hd')
        with patch('core.preview',return_value=('image/png',b'blank')),patch('catalogue.quality',return_value='空白'),patch('core.call_model',return_value=answers[0]) as api:
            self.assertEqual(self.e.infer(core.DEFAULTS,item)[0],'uncertain')
            self.assertEqual(api.call_count,1)

    def test_local_glossary(self):
        app=manager.App(self.s.root)
        first=self.ids[0]
        row=dict(self.s.row(first),name='Oak desk')
        with self.s.db() as db:db.execute('update items set data=? where id=?',(core.dump(row),first))
        with self.assertRaises(ValueError):app.dispatch('glossary',dict(id=self.ids[1],term='型号'))
        app.dispatch('glossary',dict(id=first,term='原木桌'))
        self.assertEqual(catalogue.Context(self.s).enrich(self.s.row(first))['term'],'原木桌')
        self.assertFalse(catalogue.Context(self.s).enrich(self.s.row(self.ids[1]))['term'])
        app.dispatch('glossary',dict(id=first,term=''))
        self.assertFalse(catalogue.Context(self.s).enrich(self.s.row(first))['term'])
    @patch('core.studio_active',return_value=False)
    def test_api_recovery(self,_):
        srv=HTTPServer(('127.0.0.1',0),Local);srv.seen=[];srv.fail=True
        threading.Thread(target=srv.serve_forever,daemon=True).start()
        self.addCleanup(srv.server_close);self.addCleanup(srv.shutdown)
        url='http://127.0.0.1:%s/v1'%srv.server_port
        cfg=dict(mode='api',textUrl=url,visionUrl=url,textKey='test-key',visionKey='test-vision')
        self.e.start(dict(ids=self.ids[:1],config=cfg));self.e.thread.join(6)
        self.assertIn('429',self.e.note)
        self.e=core.Engine(core.Store(self.s.root))
        self.assertEqual(self.e.status()['counts']['queued'],1)
        srv.fail=False
        with patch('core.preview',return_value=('image/png',b'fixture')):
            self.e.start(dict(resume=True,config=cfg));self.e.thread.join(6)
        self.assertEqual(self.e.status()['counts']['pending'],1)
        self.assertEqual([r[1] for r in srv.seen],['Bearer test-key','Bearer test-key','Bearer test-vision'])
        self.assertNotIn('test-key',self.e.settings.read_text('utf8'))
        self.assertNotIn('test-vision',self.e.settings.read_text('utf8'))
        self.assertNotIn('私人',str(srv.seen))
        self.assertEqual(json.loads(srv.seen[1][0]['messages'][-1]['content'])['file'],'hidden')
        self.assertNotIn('secret',str(srv.seen))
        self.assertNotIn('bundle',str(srv.seen))
        self.assertNotIn('tags',json.loads(srv.seen[1][0]['messages'][-1]['content']))
        self.assertEqual(srv.seen[1][0]['response_format'],{'type':'json_object'})
        self.assertFalse(srv.seen[1][0]['chat_template_kwargs']['enable_thinking'])
        self.assertIn('data:image/png;base64,',str(srv.seen[-1]))
        self.e.start(dict(ids=self.ids[1:],config=cfg));self.e.thread.join(6)
        self.assertEqual(self.e.status()['counts']['uncertain'],1)
        self.assertFalse(self.s.target.exists())
    def test_failure_retry(self):
        self.s.action('edit',self.rows()[:1],self.val)
        with patch('core.atomic',side_effect=PermissionError()):
            with self.assertRaises(PermissionError):self.s.action('approve',self.rows()[:1])
        self.assertTrue(self.e.status()['dirty'])
        self.s.publish()
        self.assertFalse(self.e.status()['dirty'])
        self.assertIn('桌子',self.s.target.read_text('utf8'))

if __name__=='__main__':unittest.main(verbosity=2)
