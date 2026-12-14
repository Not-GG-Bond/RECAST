from pathlib import Path
import sys, unittest
import numpy as np
from PIL import Image
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'scripts'))
import hover_sam as worker

class ShadowTests(unittest.TestCase):
    def setUp(self):
        self.mask=np.zeros((256,320),np.uint8)
        self.mask[50:136,60:260]=255
        self.surface=np.full((256,320,3),198,np.uint8)
        self.surface[self.mask>0]=[150,90,50]

    def detect(self):
        return worker.contact_shadow(Image.fromarray(self.surface),Image.fromarray(self.mask))

    def test_no_shadow(self):
        self.assertIsNone(self.detect())
        self.surface[136:]=np.arange(120,dtype=np.uint8)[:,None,None]+100
        self.assertIsNone(self.detect())
        self.surface[136:160]=56
        self.surface[160:]=208
        self.assertIsNone(self.detect())

    def test_contact_falloff(self):
        self.surface[136:]=(198-115*np.exp(-np.arange(120)/14))[:,None,None]
        shadow,tint=self.detect()
        self.assertGreater(shadow.getpixel((160,138)),shadow.getpixel((160,158)))
        self.assertEqual(shadow.getpixel((160,240)),0)
        self.assertEqual(shadow.getpixel((7,150)),0)
        self.assertEqual(max(tint),min(tint))

    def test_clipped_and_thin(self):
        self.mask[136:]=self.mask[135]
        self.assertIsNone(self.detect())
        self.mask[:]=0
        self.mask[10:170,75:81]=255
        self.assertIsNone(self.detect())

    def test_keep_openings(self):
        self.mask[68:118,95:225]=0
        worker.grid_rgb=self.surface
        self.assertIsNone(worker.loaded_dish(self.mask>0))

if __name__=='__main__':unittest.main()
