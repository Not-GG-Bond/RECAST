"""Official image --dry-run only. Checks request shape, never quotes as free proof."""
from pathlib import Path
import os,json,subprocess
ROOT=Path(__file__).resolve().parents[1];OUT=ROOT/'test-results/direction-r1'
profile=Path(os.environ['LOCALAPPDATA'])/'PSAIFill';app=profile/'flowith-service-app'
config=json.loads((profile/'flowith-service-client.json').read_text('utf-8-sig'))
env=os.environ.copy();env['FLOWITH_HOME']=str(profile/'flowith' if (profile/'flowith/canvas-session.json').exists() else Path.home()/'.flowith')
env['FLOWITH_EXPECTED_USER_ID']=config['accountId'];env['FLOWITH_UNLIMITED_MODE']='0';env['FLOWITH_AGENT']='ai-fill'
for k in ['FLOWITH_CANVAS','FLOWITH_UNLIMITED_CHANNEL']:env.pop(k,None)
models=json.loads((OUT/'free-audit-models.json').read_text('utf-8'))
rows=[]
for model in models:
    if not model.get('unlimitedEligible'):continue
    for size in model['sizes']:
        for refs in [0,2]:
            command=[str(app/'flowith-runtime/node.exe'),str(app/'flowith-cowork/scripts/index.ts'),'image','Read-only parameter audit; do not generate.','--model',model['id'],'--size',size,'--ratio','1:1','--n','1','--dry-run','--json','--quiet']
            for i in range(refs):command+=['--ref',str(ROOT/'build/direction-r1/app/web/assets'/('ref'+str(i+1)+'.png'))]
            assert '--dry-run' in command and command[2]=='image'
            try:
                r=subprocess.run(command,cwd=app,env=env,capture_output=True,encoding='utf-8',timeout=45,creationflags=subprocess.CREATE_NO_WINDOW)
                d=json.loads(r.stdout)
                valid=r.returncode==0 and d.get('jobs')==1 and len(d.get('requests',[]))==1
                row={'model':model['id'],'size':size,'ratio':'1:1','references':refs,'jobs':1,'parameterAccepted':valid,'standardEstimatedCredits':d.get('estimatedCredits'),'freeProvenByDryRun':False}
            except (OSError,ValueError,subprocess.TimeoutExpired):row={'model':model['id'],'size':size,'ratio':'1:1','references':refs,'parameterAccepted':False,'freeProvenByDryRun':False}
            rows.append(row);print(model['id'],size,refs,row['parameterAccepted'],flush=True)
            (OUT/'free-audit-flowith-parameters.json').write_text(json.dumps({'imageSubmits':0,'uploads':0,'canvasWrites':0,'rows':rows},indent=2),'utf-8')
