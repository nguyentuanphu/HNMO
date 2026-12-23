# package-run.py <folder> <step...>   Linux list for a package folder, run as user hnmo
import sys,os,subprocess,json,time,re,urllib.request,signal,glob
R=sys.argv[1]; S=R+'/save'; ok=[0,0]
def sh(c,t=300,stdin=''):
    try: r=subprocess.run(['runuser','-u','hnmo','--','env','-i','HOME='+os.environ['LAB_USER_HOME'],'PATH=/usr/bin:/bin','LANG=C.UTF-8','HNMO_DEVELOPER_HUB=off','bash','-c',f'cd "{R}" && {c}'],capture_output=True,text=True,timeout=t,input=stdin); return r.returncode,r.stdout+r.stderr
    except subprocess.TimeoutExpired as e: return 'timeout',str(e.stdout or '')[-500:]
def chk(n,c,note=''): ok[not c]+=1; print(time.strftime('%H:%M:%S',time.gmtime(time.time()+39600)),'PASS' if c else 'FAIL',n,'|',str(note)[:400],flush=True); return c
def tok():
    try: return open(S+'/host-setup.token').read().strip()
    except OSError: return 'none'
op=urllib.request.build_opener(urllib.request.ProxyHandler({}))
def api(path,body=None,port=8080,t=900):
    q=urllib.request.Request(f'http://127.0.0.1:{port}{path}',data=None if body is None else json.dumps(body).encode(),headers={'X-HNMO-Host-Token':tok(),'Content-Type':'application/json','Origin':f'http://127.0.0.1:{port}'})
    try:
        with op.open(q,timeout=t) as r: b=r.read(); c=r.status
    except urllib.error.HTTPError as e: b=e.read(); c=e.code
    except Exception as e: return 0,str(e)
    try: return c,json.loads(b)
    except Exception: return c,b[:300]
def realms():
    c,j=api('/api/control/status',t=20)
    if c!=200: return {}
    up={r['season']:r['running'] for r in j.get('realmStatuses',[])}
    return {r['realm']:(r['state'],up.get(r['realm'],r['state']=='ready')) for r in j.get('realms',[])}
def waitrun(want,t=600):
    e=time.time()+t
    while time.time()<e:
        r=realms()
        if r and all(r.get(s,('',0))[1] and r[s][0]=='ready' for s in want): return r,int(t-(e-time.time()))
        time.sleep(2)
    return realms(),'TIMEOUT'
def procs():
    o=[]
    for p in glob.glob('/proc/[0-9]*'):
        try: c=open(p+'/cmdline','rb').read().replace(b'\0',b' ').decode(); x=os.readlink(p+'/cwd')
        except Exception: continue
        if 'l108' not in c and 'shell-snapshots' not in c and (R in c or x.startswith(R)): o.append((int(p[6:]),c[:70]))
    return o
def sql(db,q): 
    pw=(json.load(open(S+'/hnmo-settings.json')).get('DatabasePassword') if os.path.exists(S+'/hnmo-settings.json') else '') or os.environ['LAB_DB_PASSWORD']
    b=glob.glob(R+'/postgres/linux-x64/bin/psql'); return sh(f"PGPASSWORD='{pw}' '{b[0] if b else 'psql'}' -h 127.0.0.1 -p {DBPORT()} -U postgres -d {db} -Atc \"{q}\"")
def DBPORT():
    return open(S+'/database/postmaster.pid').read().split('\n')[3]
def start(want,name='start'):
    t=time.time(); c,o=sh('./start-hnmo.sh'); took=int(time.time()-t); chk(name+': the command',c==0,f'{took} s'); r,s=waitrun(want); chk(name+': runs '+','.join(want),s!='TIMEOUT',f'{s} s {r}'); return o
def stop(name='stop'):
    n=len(procs()); t=time.time(); c,o=sh('./stop-hnmo.sh',700); time.sleep(1); p=procs(); chk(f'{name}: {n} programs, none left',c==0 and not p,f'{int(time.time()-t)} s rc={c} {p} {o[-200:] if p or c else ""}')
def shown(r,want): return sorted(k for k,v in r.items() if v[1])==sorted(want)
import threading
def step_fresh(ver):
    o=start(['s6'],'first start, new folder'); m=re.search(r'http://127\.0\.0\.1:8095/create-host-account#host=(\S+)',o)
    chk('sign-up link printed, right secret',bool(m) and m.group(1)==tok()); chk('offline sign-up link printed','create-host-account?offline=1#host=' in o)
    for n,u in (('sign-up page','http://127.0.0.1:8095/create-host-account'),('website','http://127.0.0.1:8080/'),('game page','http://127.0.0.1:8080/index.html')):
        try: r=op.open(u,timeout=20); chk(n+' opens',r.status==200,len(r.read()))
        except Exception as e: chk(n+' opens',False,e)
    c,j=api('/api/control/update'); chk('version',ver in json.dumps(j),json.dumps(j)[:200])
    t=time.time(); c,o=sh('./start-hnmo.sh'); chk('second start says "already running"',c==0 and 'already running' in o,f'{time.time()-t:.1f} s')
    c,o=sh('./start-hnmo.sh --rescue',60); chk('rescue with nothing to rescue',c==0 and 'nothing to rescue' in o,o[-200:])
    c,o=sh("HNMO_ADMIN_PASSWORD='"+os.environ['LAB_PASSWORD']+"' ./start-hnmo.sh --create-admin --email host@example.com --name labhost --accept-disclaimer",120); chk('host account from the command line',c==0,o[-250:])
    c,o=sh("HNMO_ADMIN_PASSWORD='"+os.environ['LAB_PASSWORD']+"' ./start-hnmo.sh --create-admin --email b@example.com --name second --accept-disclaimer",120); chk('a second first account is refused',c==1 and 'exists already' in o,o[-150:])
    t=time.time(); c,o=sh('./start-hnmo.sh'); chk('after the sign-up: admin address, no sign-up link','server-control' in o and '#host=' not in o,o[-200:])
def dbs():
    c,o=sql('postgres',"select datname from pg_database where not datistemplate and datname<>'postgres' order by 1"); return o.split()
def mark(v):
    for d in dbs(): sql(d,f"create table if not exists public.lab_mark(v text); delete from public.lab_mark; insert into public.lab_mark values('{v}')")
def marks(): return {d:sql(d,'select v from public.lab_mark')[1].strip() for d in dbs()}
def step_backup(want):
    d0=dbs(); mark('before'); c,j=api('/api/control/backup?manual=true',{}); f=j.get('backup',{}).get('fileName') if c==200 else None
    chk('backup with the databases',c==200 and j.get('databaseDump'),(f,d0)); mark('after'); chk('marks changed',set(marks().values())=={'after'},marks())
    t=time.time(); c,j=api('/api/control/restore',{'fileName':f}); chk('restore',c==200 and j.get('dbRestored') and j.get('restarted'),f'{int(time.time()-t)} s {c} {j}')
    r,s=waitrun(want,300); m=marks(); chk('restore: all databases are back, seasons run',s!='TIMEOUT' and len(m)==len(d0) and set(m.values())=={'before'},(m,r)); return f
def step_rescue(want,f,delays=(0.0,0.15,0.4,0.8,1.5)):
    if os.environ.get('NORESCUE'): return
    done=0
    for delay in delays:
        mark('newest'); d0=dbs(); th=threading.Thread(target=lambda:api('/api/control/restore',{'fileName':f})); th.start(); e=time.time()+60; D=S+'/restore-snapshots'; had=set(os.listdir(D)) if os.path.isdir(D) else set()
        while time.time()<e and not (os.path.isdir(D) and set(os.listdir(D))-had): time.sleep(.02)
        time.sleep(delay)
        quiet=0
        while quiet<3:   # also programs which were just being started; then the 1.7 s which killed programs stay visible in this container
            left=procs(); quiet=0 if left else quiet+1
            for p,c in left:
                try: os.kill(p,9)
                except OSError: pass
            time.sleep(1 if not left else .01)
        th.join(30)
        while procs() or os.path.exists('/proc/'+open(S+'/hnmo.pid').read().strip()): time.sleep(.2)
        snap=os.path.isdir(S+'/restore-snapshots') and os.listdir(S+'/restore-snapshots')
        c,o=sh('./start-hnmo.sh'); 
        for i in range(60):
            c,j=api('/api/control/status',t=20)
            if c==200 and (j.get('database') or i>=8): break
            time.sleep(2)
        time.sleep(5); c,o=sh('./start-hnmo.sh --rescue',900,'n\n'); found='nothing to rescue' not in o
        print('   killed',delay,'s after the rescue copy began',snap,'; rescue says:',o.strip()[:260].replace('\n',' / '),flush=True)
        if found:
            chk('rescue: "no" changes nothing',c==2 and 'Nothing was changed' in o,c); c,o=sh('./start-hnmo.sh --rescue --yes',900); chk('rescue --yes',c==0,o[-300:])
        r,s=waitrun(want,400); m=marks(); chk(f'computer dies in a restore (+{delay} s): data complete, seasons run',s!='TIMEOUT' and len(m)==len(d0) and len(set(m.values()))==1 and set(m.values())<={'newest','before'},(m,r)); 
        done+=found
    chk('at least one restore was caught halfway',done>0,done)
def step_earlystop(want):
    for d in (1,6):
        sh('./start-hnmo.sh'); time.sleep(d); stop(f'stop {d} s after a start')
    start(want,'start again'); m=marks(); chk('data still there',len(set(m.values()))==1,m)
if __name__=='__main__' and len(sys.argv)>2 and sys.argv[2]=='one':
    try:
        step_fresh(sys.argv[3]); f=step_backup(['s6']); step_rescue(['s6'],f); stop(); step_earlystop(['s6']); stop('last stop')
    finally: print(f'{ok[0]} passed, {ok[1]} failed LISTDONE')
if __name__=='__main__' and len(sys.argv)>2 and sys.argv[2]=='one2':
    try:
        f=sorted(os.listdir(S+'/backups'))[0]; start(['s6'],'start'); step_rescue(['s6'],f); stop(); step_earlystop(['s6']); stop('last stop')
    finally: print(f'{ok[0]} passed, {ok[1]} failed LISTDONE')
if __name__=='__main__' and len(sys.argv)>2 and sys.argv[2]=='early':
    try: start(['s6'],'start'); step_earlystop(['s6']); stop('last stop')
    finally: print(f'{ok[0]} passed, {ok[1]} failed LISTDONE')
if __name__=='__main__' and len(sys.argv)>2 and sys.argv[2]=='old':   # 1.0.7 with four seasons
    os.makedirs(S,exist_ok=True); json.dump({"SeasonSixEnabled":True,"SeasonNineEnabled":True,"ArenaEnabled":True,"ClassicEnabled":True,"LauncherEnabled":True},open(S+'/hnmo-settings.json','w')); sh('true'); subprocess.run(['chown','-R','hnmo',S])
    try: start(['s6','s9','arena'],'1.0.7 with its three seasons'); print(dbs()); mark('from107'); print(marks()); stop('1.0.7 stop')
    finally: print(f'{ok[0]} passed, {ok[1]} failed OLDDONE')
if __name__=='__main__' and len(sys.argv)>2 and sys.argv[2]=='four':
    W=sys.argv[3].split(',') if len(sys.argv)>3 else ['s6','s9','arena','classic']
    try:
        start(W,'1.0.8 over 1.0.7, no Hub link'); m=marks(); chk('data of 1.0.7 is there',sum(v=='from107' for v in m.values())>=3,m)
        stop('stop'); start(W,'second start'); f=step_backup(W); step_rescue(W,f,[float(x) for x in os.environ.get("DELAYS","0,0.15,0.4,0.8,1.5").split(",")]); stop('stop again')
    finally: print(f'{ok[0]} passed, {ok[1]} failed FOURDONE')
if __name__=='__main__' and len(sys.argv)>2 and sys.argv[2]=='crash':   # crash test: seasons, delays
    W=sys.argv[3].split(',')
    try: start(W,'start'); f=step_backup(W); step_rescue(W,f,[float(x) for x in sys.argv[4].split(',')]); stop('last stop')
    finally: print(f'{ok[0]} passed, {ok[1]} failed CRASHDONE')
if __name__=='__main__' and len(sys.argv)>2 and sys.argv[2]=='classic':
    try: start(['classic'],'Classic alone, new folder'); stop('stop Classic')
    finally: print(f'{ok[0]} passed, {ok[1]} failed CLASSICDONE')
if __name__=='__main__' and len(sys.argv)>3 and sys.argv[2]=='twice':
    W=sys.argv[3].split(',')
    try:
        for n in ('first start','second start'):
            start(W,n); r=realms(); chk(n+': only these seasons run',shown(r,W),r); m=marks(); chk(n+': data is there',sum(v=='from107' for v in m.values())>=3,m); stop('stop')
    finally: print(f'{ok[0]} passed, {ok[1]} failed TWICEDONE')
