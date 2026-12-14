"""Read-only diagnosis with the installed official CLI; no image command or upload."""
from pathlib import Path
import json,os,subprocess
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results/direction-r1'
profile=Path(os.environ['LOCALAPPDATA'])/'PSAIFill'
app=profile/'flowith-service-app'
config=json.loads((profile/'flowith-service-client.json').read_text('utf-8-sig'))
env=os.environ.copy()
env['FLOWITH_HOME']=str(profile/'flowith' if (profile/'flowith/canvas-session.json').exists() else Path.home()/'.flowith')
env['FLOWITH_AGENT']='ai-fill'
env['FLOWITH_EXPECTED_USER_ID']=config['accountId']
env['FLOWITH_UNLIMITED_MODE']='0'
for key in ['FLOWITH_CANVAS','FLOWITH_UNLIMITED_CHANNEL']:env.pop(key,None)
rows=[]
for model in json.loads((OUT/'free-audit-models.json').read_text('utf-8')):
    if os.environ.get('FREE_AUDIT_ONLY') and model['id']!=os.environ['FREE_AUDIT_ONLY']:continue
    command=[str(app/'flowith-runtime/node.exe'),str(app/'flowith-cowork/scripts/index.ts'),'unlimited-precheck','--model',model['id'],'--channel','channel1','--n','1','--user-id',config['accountId'],'--json','--quiet']
    try:
        r=subprocess.run(command,cwd=app,env=env,capture_output=True,encoding='utf-8',timeout=45,creationflags=subprocess.CREATE_NO_WINDOW)
        # Never persist stdout/stderr: upstream diagnostics can include account data.
        try:d=json.loads(r.stdout)
        except (ValueError,TypeError):d={}
        code=d.get('error','')
        if isinstance(code,dict):code=code.get('code','')
        known={'UNLIMITED_NOT_ELIGIBLE','UNLIMITED_PRECHECK_FAILED','UNLIMITED_QUEUE_BUSY','ACCOUNT_MISMATCH','NOT_LOGGED_IN'}
        status='approved' if r.returncode==0 and d.get('eligible') is True and d.get('precheck')=='passed' else code if code in known else 'unconfirmed'
    except (OSError,subprocess.TimeoutExpired):status='unconfirmed'
    rows.append({'model':model['id'],'status':status,'count':1})
    target='free-audit-flowith-diagnosis.json' if not os.environ.get('FREE_AUDIT_ONLY') else 'free-audit-flowith-recheck.json'
    (OUT/target).write_text(json.dumps({'imageSubmits':0,'rows':rows},indent=2),'utf-8')
    print(model['id'],status,flush=True)
