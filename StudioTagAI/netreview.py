"""Read-only evidence broker. Model requests a search, never chooses the destination."""
import contextlib
import hashlib
import http.client
import json
import re
import time
import unicodedata
from urllib.parse import urlsplit


def norm(text):
    return re.sub(r'[\W_]+', '', unicodedata.normalize('NFKC', text).casefold())


def route(item, decision, rules, blocked=False):
    """Only vetted public terms, never interpolate file names or model output."""
    if blocked or decision.get('search') is not True or decision.get('tag') in range(29, 34):
        return None
    for pattern, query in rules.items():
        if norm(pattern) and norm(pattern) in norm(item):
            if not re.fullmatch(r'[\w \-Ⅳ+’·]{3,90}', query):
                raise ValueError('Invalid public term')
            return query
    return None


def clean(s):
    return ' '.join(re.sub(r'[\x00-\x1f<>]', ' ', s).split())


def sources(text, query):
    result = []
    words = set(re.findall(r'[a-z0-9-]{4,}', query.casefold()))
    for block in re.split(r'(?m)^Title: ', text.replace('\r',''))[1:]:
        title, _, tail = block.partition('\n')
        line = re.match(r'URL: (https://[^\s<>]+)', tail)
        if not line or not title.strip():
            continue
        url = line[1]
        try:
            host = urlsplit(url).hostname or ''
        except ValueError:
            continue
        if (not re.fullmatch(r'[\w.-]+\.[a-z]{2,20}', host) or
                re.search(r'[@\\\[\]\x60]|(?i:token|api_key|auth)=', url) or
                len(url)>500 or any(x['url']==url for x in result)):
            continue
        raw = re.split(r'(?m)^(?:Highlights|Text|Content):', tail, maxsplit=1)
        snippet = clean(re.sub(r'https?://\S+', ' ',raw[-1])) if len(raw)==2 else ''
        pos = max(range(0, max(1,len(snippet)-100), 140),
                  key=lambda i:sum(len(w) for w in words if w in snippet[i:i+370].casefold()))
        result.append(dict(id=len(result)+1, title=clean(title)[:125],
                           excerpt=snippet[pos:pos+370], url=url, host=host))
        if len(result) == 5:
            break
    return result


def search(query, allowed):
    if query not in allowed:
        raise ValueError('Unapproved query')
    args = dict(query=query, numResults=5)
    request = dict(jsonrpc='2.0', id=1, method='tools/call',
                   params=dict(name='web_search_exa', arguments=args))
    with contextlib.closing(http.client.HTTPSConnection('mcp.exa.ai',timeout=32)) as conn:
        conn.request('POST','/mcp',json.dumps(request).encode(),
                     {'Content-Type':'application/json','Accept':'application/json, text/event-stream'})
        resp = conn.getresponse()
        if resp.status!=200:
            raise RuntimeError('HTTP '+str(resp.status))
        raw = resp.read(2000000).decode()
    obj = json.loads(next((s[5:].strip() for s in raw.splitlines() if s.startswith('data:')),raw))
    if obj.get('result',{}).get('isError') or 'error' in obj:
        raise RuntimeError('Search unavailable')
    content = '\n'.join(x['text'] for x in obj['result']['content'] if x['type']=='text')
    if 'rate limit' in content[:200].casefold() and not content.startswith('Title:'):
        raise RuntimeError('Rate limited')
    return sources(content,query)


def fetch(query, allowed, folder, save, ttl=7*86400):
    path = folder/(hashlib.sha256(query.encode()).hexdigest()+'.json')
    if path.exists():
        item = json.loads(path.read_text(encoding='utf8'))
        if item['query']==query and time.time()-item['ts']<ttl:
            return item,True
    item = dict(query=query, ts=time.time(), pages=search(query, allowed))
    if item['pages']:
        save(path,item)
    return item,False


def supported(answer, pages):
    idx = answer.get('source')
    if type(idx)!=int or not 1<=idx<=len(pages):
        return False
    page=pages[idx-1]
    quote=answer.get('quote','')
    return (page['id']==idx and 3<=len(norm(quote)) and len(quote)<=36
            and (quote in page['title'] or quote in page['excerpt']))
