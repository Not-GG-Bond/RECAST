"""Refresh only the chat comparison at the previous candidate's viewport."""
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parent))
import run_prompt_corner_review as fixture

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / 'build/direction-r1/app'
fixture.OUT = ROOT / 'test-results/direction-r1/chat-capture'
fixture.AUDIT = r'''
        ClientSize=new Size(1080,800);await Navigate("index.html");await Until("!!window.directionReview");
        await Eval("directionReview.show('chat')");await Capture("chat-light");
        await Eval("document.documentElement.dataset.theme='dark'");await Capture("chat-dark");
        await Assert("innerWidth===1080 && innerHeight===800 && uiErrors.length===0", "Chat comparison uses the exact previous viewport, with no page errors");
    }
}
'''

if __name__ == '__main__':
    fixture.run('chat-only', APP)
