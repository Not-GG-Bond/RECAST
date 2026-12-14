"""Capture a short isolated WebView sequence, including a reversal. Not a PS video."""
from pathlib import Path
import json
import sys
from PIL import Image
sys.path.insert(0,str(Path(__file__).resolve().parent))
import run_prompt_corner_review as fixture
ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'build/direction-r1/app'
fixture.OUT=ROOT/'test-results/direction-r1/motion'
fixture.AUDIT=r'''
        ClientSize=new Size(680,820);await Navigate("index.html");await Until("!!window.directionReview");
        string folder=Path.Combine(root,"test-results","ios-preview","motion");Directory.CreateDirectory(folder);
        var stamps=new System.Collections.Generic.List<object>();
        for(int i=0;i<16;i++){
            if(i==1)await Eval("directionReview.setMenu(true)");
            if(i==3)await Eval("directionReview.setMenu(false)");
            if(i==4)await Eval("directionReview.setMenu(true)");
            if(i==10)await Eval("document.querySelector('.model-row[data-channel=flowith]').click()");
            string before=await Eval("performance.now()");
            using(var file=File.Create(Path.Combine(folder,"frame-"+i.ToString("D2")+".png")))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
            string after=await Eval("performance.now()");
            stamps.Add(new{frame=i,start=before,end=after});await Task.Delay(24);
        }
        File.WriteAllText(Path.Combine(folder,"capture.json"),Json.Encode(new{scope="Actual isolated WebView screenshot sequence, not Photoshop; timestamps bracket each capture",frames=stamps,metrics=await Eval("JSON.stringify(directionReview.metrics)")}));
        await Assert("directionReview.selected.channel==='flowith' && !directionReview.menuOpen && directionReview.pending()===0","Recorded open-close-reverse-select sequence settles to a single committed selection");
    }
}
'''
if __name__=='__main__':
    fixture.run('motion',APP)
    folder=APP/'test-results/ios-preview/motion'
    data=json.loads((folder/'capture.json').read_text('utf-8-sig'))
    while isinstance(data['metrics'],str):data['metrics']=json.loads(data['metrics'])
    (folder/'capture.json').write_text(json.dumps(data,ensure_ascii=False,indent=2),'utf-8')
    images=[Image.open(folder/f'frame-{i:02d}.png').convert('RGB') for i in range(16)]
    stamps=[float(f['end']) for f in data['frames']]
    durations=[max(20,round(stamps[i+1]-stamps[i])) for i in range(15)]+[800]
    images[0].save(folder/'interaction.webp',save_all=True,append_images=images[1:],duration=durations,loop=0,lossless=True)
    print(folder/'interaction.webp')
