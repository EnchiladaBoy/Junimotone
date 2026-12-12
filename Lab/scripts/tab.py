import json,sys
# Compact table: one row per monster, columns per count. tab.py <file.jsonl> [file2.jsonl for comparison]
def load(f):
    r={}
    for l in open(f):
        d=json.loads(l)
        if 'name' in d: r[d['name']]=d
    return r
a=load(sys.argv[1]); b=load(sys.argv[2]) if len(sys.argv)>2 else None
tot=[0,0,0]; totb=0
for n,d in a.items():
    st=','.join(f"{k}:{v}" for k,v in d['byState'].items())
    cmp=''
    if b is not None and n in b: cmp=f" (was {b[n]['hits']})"; totb+=b[n]['hits']
    tot[0]+=d['contactHits']; tot[1]+=d['shotHits']; tot[2]+=d['otherHits']
    flag = '' if d['hits']==0 else ' <<<'
    print(f"{n:38} hits {d['hits']:3}{cmp:10} touch {d['contactHits']:2} shot {d['shotHits']:2} other {d['otherHits']:2} [{st:28}] blk {d['blocks']:2} par {d['parries']:2} sw {d['swings']:3}/{d['swingsThatHit']:3} swat {d['shotsSwatted']:2} kills {d['kills']:3} deb {d['debuffs']}{' NOTE '+d['note'] if d.get('note') else ''}{flag}")
print('TOTAL hits', sum(tot), 'touch',tot[0],'shot',tot[1],'other',tot[2], f'(was {totb})' if b else '', 'scenarios',len(a), 'clean', sum(1 for d in a.values() if d['hits']==0))
