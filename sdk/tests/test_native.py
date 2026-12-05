"""Exercise the actual C++ DLL through ctypes; no .NET runtime or Python packages."""
import concurrent.futures
import ctypes as C
import hashlib
import json
from pathlib import Path
import struct
import sys
import tempfile
import unittest
import zipfile
import zlib

DLL = Path(sys.argv.pop(1) if len(sys.argv) > 1 else 'sdk/dist/win-x64/comiciso.dll').resolve()
_dll_dir = __import__('os').add_dll_directory(str(DLL.parent))
api = C.CDLL(str(DLL))
u64, u32, ptr = C.c_uint64, C.c_uint32, C.c_void_p
class Error(C.Structure): _fields_ = [('message', C.c_char * 512)]
ep = C.POINTER(Error)
api.ciso_open.argtypes = [C.c_char_p, C.POINTER(u64), ep]
api.ciso_read.argtypes = [u64, ptr, u64, C.POINTER(u64), ep]
api.ciso_render.argtypes = [u64, u32, C.c_char_p, u32, u32, ptr, u64, C.POINTER(u64), ep]
api.ciso_close.argtypes = [u64, ep]
for name in ['open', 'read', 'render', 'close']: getattr(api, 'ciso_' + name).restype = C.c_int32

def png(w, h, color):
    def chunk(t, d): return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t+d))
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) + chunk(b'IDAT', zlib.compress((b'\0'+bytes(color)*w)*h)) + chunk(b'IEND', b'')

def fixture(path, rtl=False):
    manifest = f'''<comic version="1.0" xmlns="https://comiciso.org/ns/manifest/1.0"><metadata><title>Test è 日本語</title><defaultLanguage>it</defaultLanguage><readingDirection>{'rtl' if rtl else 'ltr'}</readingDirection></metadata><languages><language code="it" name="Italiano" file="locales/it.xml"/><language code="en" name="English" file="locales/en.xml"/></languages><fonts><font id="test" family="Balsamiq Sans" file="fonts/test.ttf"/></fonts><pages><page id="second-id" file="pages/a.png" width="40" height="60"/><page id="first-id" file="pages/b.png" width="40" height="60"/></pages></comic>'''
    layout = '''<layout version="1.0" xmlns="https://comiciso.org/ns/layout/1.0"><styles><style id="s" fontId="test" fontSize="5" color="#000000"/></styles><pages><page id="second-id"><region id="r" originalLanguage="it" style="s"><shape type="rect" x="10" y="20" width="20" height="20"/><background color="#FFFFFF"/></region></page></pages></layout>'''
    with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED) as z:
        z.writestr('mimetype', 'application/vnd.comiciso+zip', compress_type=zipfile.ZIP_STORED)
        z.writestr('manifest.xml', manifest); z.writestr('layout.xml', layout)
        for lang,text in [('it','Originale'),('en','HELLO')]:
            z.writestr(f'locales/{lang}.xml', f'<locale lang="{lang}" xmlns="https://comiciso.org/ns/locale/1.0"><entries><entry regionId="r">{text}</entry></entries></locale>')
        z.writestr('pages/a.png', png(40,60,(20,80,140))); z.writestr('pages/b.png', png(40,60,(180,60,30)))
        font = Path(__file__).resolve().parent/'fixtures/BalsamiqSans-Regular.ttf'
        z.writestr('fonts/test.ttf', font.read_bytes())
        z.writestr('fonts/licenses/BalsamiqSans-OFL.txt', font.with_name('BalsamiqSans-OFL.txt').read_bytes())

class NativeTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.path = Path(self.tmp.name)/'fumetto è 日本語.ciso'
        fixture(self.path); self.original = hashlib.sha256(self.path.read_bytes()).digest()
        self.h, self.err = u64(), Error()
        self.assertEqual(api.ciso_open(str(self.path).encode(), C.byref(self.h), C.byref(self.err)),0,self.err.message)
    def tearDown(self):
        if self.h.value: api.ciso_close(self.h, None)
        self.assertEqual(hashlib.sha256(self.path.read_bytes()).digest(), self.original)
        self.tmp.cleanup()
    def render(self, page=1, lang=b'it', w=40, h=60):
        size, error = u64(), Error()
        self.assertEqual(api.ciso_render(self.h,page,lang,w,h,None,0,C.byref(size),C.byref(error)),1,error.message)
        b = C.create_string_buffer(size.value)
        self.assertEqual(api.ciso_render(self.h,page,lang,w,h,b,len(b),C.byref(size),C.byref(error)),0,error.message)
        return b.raw
    def test_metadata_and_utf8_paths(self):
        n=u64(); self.assertEqual(api.ciso_read(self.h,None,0,C.byref(n),None),1)
        b=C.create_string_buffer(n.value); self.assertEqual(api.ciso_read(self.h,b,len(b),C.byref(n),None),0)
        m=json.loads(b.value); self.assertEqual(m['title'],'Test è 日本語'); self.assertEqual(m['pageCount'],2)
        self.assertEqual(m['pages'][0]['id'],'second-id'); self.assertEqual(m['languages'][1]['code'],'en')
    def test_bmp_original_pixels_translation_and_page_order(self):
        a=self.render(); self.assertEqual(a[:2],b'BM'); self.assertEqual(struct.unpack_from('<I',a,2)[0],len(a))
        self.assertEqual(struct.unpack_from('<ii',a,18),(40,60)); self.assertEqual(struct.unpack_from('<H',a,28)[0],24)
        self.assertEqual(a[54:], bytes((140,80,20))*40*60)
        en=self.render(lang=b'en'); self.assertNotEqual(a,en)
        self.assertEqual(en[54:57],bytes((140,80,20)))
        self.assertEqual(self.render(2)[54:57],bytes((30,60,180)))
        self.assertEqual(self.render(lang=None),a); self.assertEqual(self.render(lang=b'IT'),a)
    def test_exact_resolution_letterbox_and_aspect(self):
        a=self.render(w=60,h=60); self.assertEqual(struct.unpack_from('<ii',a,18),(60,60))
        self.assertEqual(a[54:57],b'\xff'*3); self.assertEqual(a[54+10*3:54+11*3],bytes((140,80,20)))
        a=self.render(w=41,h=0); self.assertEqual(struct.unpack_from('<ii',a,18),(41,62))
        self.assertEqual(len(a),54+124*62)
        self.assertEqual(struct.unpack_from('<ii',self.render(w=0,h=90),18),(60,90))
    def test_errors_buffers_and_closed_handles(self):
        n=u64(); b=C.create_string_buffer(b'UNTOUCHED')
        self.assertEqual(api.ciso_render(self.h,1,b'it',40,60,b,3,C.byref(n),None),1)
        self.assertEqual(b.value,b'UNTOUCHED'); self.assertGreater(n.value,3)
        for page,lang,w,h,expected in [(0,b'it',40,60,-5),(3,b'it',40,60,-5),(1,b'zz',40,60,-6),(1,b'it',20000,60,-1)]:
            self.assertEqual(api.ciso_render(self.h,page,lang,w,h,None,0,C.byref(n),C.byref(self.err)),expected)
            self.assertTrue(self.err.message)
        self.assertEqual(api.ciso_read(999999,None,0,C.byref(n),None),-2)
        self.assertEqual(api.ciso_render(self.h,1,None,40,60,None,0,None,None),-1)
        old=self.h.value; self.assertEqual(api.ciso_close(self.h,None),0); self.h.value=0
        self.assertEqual(api.ciso_close(old,None),-2); self.assertEqual(api.ciso_read(old,None,0,C.byref(n),None),-2)
    def test_invalid_archive_and_missing_file(self):
        h=u64(100); bad=Path(self.tmp.name)/'bad.ciso'; bad.write_bytes(b'bad')
        self.assertEqual(api.ciso_open(str(bad).encode(),C.byref(h),None),-3); self.assertEqual(h.value,0)
        self.assertEqual(api.ciso_open(b'Z:/not-found-comiciso.ciso',C.byref(h),None),-4)
        self.assertEqual(api.ciso_open(None,C.byref(h),None),-1)
        with zipfile.ZipFile(bad,'w') as z: z.writestr('../evil','bad')
        self.assertEqual(api.ciso_open(str(bad).encode(),C.byref(h),None),-3)
    def test_concurrent_reads_and_renders(self):
        with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
            results=list(pool.map(lambda _: self.render(),range(16)))
        self.assertTrue(all(b==results[0] for b in results))

if __name__ == '__main__': unittest.main()
