"""A local stdio MCP for an already running Windows Photoshop.

No AI Fill dependency, TCP listener, automatic launch, retry or periodic polling.
"""
from __future__ import annotations

import json
import ctypes
from ctypes import wintypes
import os
from pathlib import Path
import re
import threading
import time
from typing import Any
import uuid

import pythoncom
import pywintypes
import win32com.client
import win32event
from mcp.server.mcpserver import MCPServer
from mcp.types import ToolAnnotations

VERSION = "1.0.1"
STATE = Path(os.environ.get("PS_MCP_DATA_DIR", str(Path.home() / "AppData/Local/PhotoshopMCP")))
OUTPUT = STATE / "exports"
LOCK = threading.Lock()
# Shared with PhotoshopScriptGate. Only hold across the synchronous COM operation.
SCRIPT_GATE = r"Local\DesignFlow.Link.Photoshop.Script.v1"
OWNED: dict[int, tuple[str, tuple[int, int]]] = {}


def photoshop_session() -> tuple[int, int]:
    """Bind ownership to one live Photoshop PID and its exact creation FILETIME.

    Document IDs and even Windows PIDs may be reused after Photoshop restarts.
    Refuse ownership-sensitive operations if the live process is ambiguous.
    This uses only process metadata, never starts or activates an application.
    """
    class ProcessEntry(ctypes.Structure):
        _fields_ = [("size", wintypes.DWORD), ("usage", wintypes.DWORD),
                    ("pid", wintypes.DWORD), ("heap", ctypes.c_size_t),
                    ("module", wintypes.DWORD), ("threads", wintypes.DWORD),
                    ("parent", wintypes.DWORD), ("priority", wintypes.LONG),
                    ("flags", wintypes.DWORD), ("exe", wintypes.WCHAR * 260)]

    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
    kernel.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    kernel.Process32FirstW.argtypes = [wintypes.HANDLE, ctypes.POINTER(ProcessEntry)]
    kernel.Process32FirstW.restype = wintypes.BOOL
    kernel.Process32NextW.argtypes = kernel.Process32FirstW.argtypes
    kernel.Process32NextW.restype = wintypes.BOOL
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
    kernel.GetProcessTimes.restype = wintypes.BOOL
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel.CloseHandle.restype = wintypes.BOOL

    snapshot = kernel.CreateToolhelp32Snapshot(2, 0)  # TH32CS_SNAPPROCESS
    if snapshot == ctypes.c_void_p(-1).value:
        raise RuntimeError("Cannot verify the Photoshop process; no document will be created or closed.")
    pids = []
    try:
        entry = ProcessEntry()
        entry.size = ctypes.sizeof(entry)
        found = kernel.Process32FirstW(snapshot, ctypes.byref(entry))
        while found:
            if entry.exe.casefold() == "photoshop.exe":
                pids.append(entry.pid)
            found = kernel.Process32NextW(snapshot, ctypes.byref(entry))
        if ctypes.get_last_error() != 18:  # ERROR_NO_MORE_FILES
            raise RuntimeError("Cannot enumerate the complete Photoshop process list.")
    finally:
        kernel.CloseHandle(snapshot)
    if len(pids) != 1:
        raise RuntimeError("Test-document ownership requires exactly one running Photoshop process.")
    handle = kernel.OpenProcess(0x1000, False, pids[0])  # PROCESS_QUERY_LIMITED_INFORMATION
    if not handle:
        raise RuntimeError("Cannot verify the Photoshop process lifetime.")
    try:
        created, exited, kernel_time, user_time = (wintypes.FILETIME() for _ in range(4))
        if not kernel.GetProcessTimes(handle, ctypes.byref(created), ctypes.byref(exited), ctypes.byref(kernel_time), ctypes.byref(user_time)):
            raise RuntimeError("Cannot verify the Photoshop process lifetime.")
        return pids[0], (created.dwHighDateTime << 32) | created.dwLowDateTime
    finally:
        kernel.CloseHandle(handle)

mcp = MCPServer(
    "photoshop", version=VERSION, log_level="WARNING",
    instructions=(
        "Control only an already running Windows Adobe Photoshop. First call ps_list_documents. "
        "Document writes require both the current document ID and exact name. Never modify or close "
        "an unrelated document. COM scripts can briefly block Photoshop and switch its canvas; this "
        "MCP does not promise concurrent editing or invisible background execution. Do not retry an "
        "ambiguous write automatically. There is no automatic polling or AI Fill dependency."
    ),
)
READ = ToolAnnotations(readOnlyHint=True, destructiveHint=False, openWorldHint=False)
WRITE = ToolAnnotations(readOnlyHint=False, destructiveHint=False, openWorldHint=False)

# ExtendScript has no guaranteed native JSON implementation.
JSON_JS = r'''
function encode(v){
 if(v===null||typeof v==='undefined')return 'null';
 if(typeof v==='string')return '"'+v.replace(/[\\"\u0000-\u001f\u2028\u2029]/g,function(c){return '\\u'+('0000'+c.charCodeAt(0).toString(16)).slice(-4);})+'"';
 if(typeof v==='number')return isFinite(v)?String(v):'null';
 if(typeof v==='boolean')return String(v);
 var a=[],i;if(v instanceof Array){for(i=0;i<v.length;i++)a.push(encode(v[i]));return '['+a.join(',')+']';}
 for(i in v)if(v.hasOwnProperty(i))a.push(encode(String(i))+':'+encode(v[i]));return '{'+a.join(',')+'}';
}
function findDoc(id,name){
 for(var i=0;i<app.documents.length;i++){var d=app.documents[i];if(d.id===id){if(d.name!==name)throw Error('Target name changed; read documents again.');return d;}}
 throw Error('Target document is closed or belongs to a different Photoshop session.');
}
function historyId(d){try{var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));r.putIdentifier(charIDToTypeID('Dcmn'),d.id);return executeActionGet(r).getInteger(stringIDToTypeID('ID'));}catch(e){return null;}}
function docInfo(d){return {id:d.id,name:d.name,width:d.width.as('px'),height:d.height.as('px'),resolution:d.resolution,saved:d.saved,mode:String(d.mode),bits:String(d.bitsPerChannel),active:app.activeDocument.id===d.id,historyId:historyId(d)};}
function findLayer(layers,id){for(var i=0;i<layers.length;i++){var l=layers[i];if(l.id===id)return l;if(l.typename==='LayerSet'){var found=findLayer(l.layers,id);if(found)return found;}}return null;}
'''


def quote(value: Any) -> str:
    return json.dumps(value, ensure_ascii=True, allow_nan=False)


def execute(body: str, *, mutation: bool = False, track_session: bool = False, expected_session: tuple[int, int] | None = None) -> dict[str, Any]:
    """One serialized COM call. GetActiveObject never starts a second Photoshop."""
    request_id = uuid.uuid4().hex
    start = time.monotonic()
    STATE.mkdir(parents=True, exist_ok=True)
    record: dict[str, Any] = {"requestId": request_id, "mutation": mutation, "startedEpoch": time.time()}
    with LOCK:
        pythoncom.CoInitialize()
        app = None
        invoked = False
        gate, acquired = None, False
        try:
            gate = win32event.CreateMutex(None, False, SCRIPT_GATE)
            wait = win32event.WaitForSingleObject(gate, 0)
            acquired = wait in (win32event.WAIT_OBJECT_0, win32event.WAIT_ABANDONED)
            if wait != win32event.WAIT_OBJECT_0:
                record.update(ok=False, executionState="not-started")
                return {"ok": False, "requestId": request_id, "executionState": "not-started",
                        "error": "Photoshop is busy or the previous writer exited. Verify the target before retrying."}
            session = photoshop_session() if track_session or expected_session is not None else None
            if expected_session is not None and session != expected_session:
                raise RuntimeError("Photoshop restarted; this MCP no longer owns that document. It will not be closed.")
            app = win32com.client.GetActiveObject("Photoshop.Application")
            if session is not None and photoshop_session() != session:
                raise RuntimeError("Photoshop changed while connecting; no document action was sent.")
            script = "(function(){" + JSON_JS + "try{return encode({ok:true,value:(function(){" + body + "})()});}catch(e){return encode({ok:false,error:String(e),line:e.line||null});}})()"
            invoked = True
            raw = app.DoJavaScript(script)
            result = json.loads(str(raw))
            if not isinstance(result, dict) or not isinstance(result.get("ok"), bool):
                raise ValueError("Invalid Photoshop reply")
            result.update(requestId=request_id, elapsedMs=round((time.monotonic() - start) * 1000))
            if track_session and result["ok"]:
                result["_ownerSession"] = session
            if not result["ok"]:
                result["executionState"] = "may-have-partial-changes" if mutation else "read-failed"
            record.update(ok=result["ok"], executionState=result.get("executionState", "returned"))
            return result
        except pywintypes.com_error as error:
            code = error.hresult & 0xFFFFFFFF
            rejected = code in (0x80010001, 0x8001010A)
            state = "not-started" if not invoked or rejected else ("unknown-do-not-retry" if mutation else "read-failed")
            record.update(ok=False, executionState=state, hresult=f"0x{code:08X}")
            return {"ok": False, "requestId": request_id, "executionState": state,
                    "error": "Photoshop is busy or in a dialog; no automatic retry." if rejected else "Cannot complete the Photoshop COM call; confirm Photoshop is open.",
                    "hresult": record["hresult"]}
        except Exception as error:
            state = ("unknown-do-not-retry" if invoked else "not-started") if mutation else "read-failed"
            record.update(ok=False, executionState=state)
            return {"ok": False, "requestId": request_id, "executionState": state, "error": str(error)}
        finally:
            app = None
            try:
                if acquired:
                    win32event.ReleaseMutex(gate)
            finally:
                if gate is not None:
                    gate.Close()
                pythoncom.CoUninitialize()
            record["elapsedMs"] = round((time.monotonic() - start) * 1000)
            # Audit only IDs/timing/outcome, never script text, image bytes or credentials.
            try:
                with (STATE / "operations.jsonl").open("a", encoding="utf-8") as stream:
                    stream.write(json.dumps(record, ensure_ascii=False) + "\n")
            except OSError:
                pass


def target(document_id: int, expected_name: str, body: str, *, activate: bool = True, mutation: bool = True) -> dict[str, Any]:
    if document_id <= 0 or not expected_name:
        raise ValueError("Use a positive document_id and the exact expected_name from ps_list_documents.")
    return execute(
        "var original=app.documents.length?app.activeDocument:null,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs;"
        "var doc=findDoc(" + quote(document_id) + "," + quote(expected_name) + ");"
        "try{app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;"
        + ("app.activeDocument=doc;if(app.activeDocument.id!==doc.id)throw Error('Target activation failed');" if activate else "")
        + body
        + "}finally{app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;if(original){try{if(app.activeDocument.id!==original.id)app.activeDocument=original;}catch(ignore){}}}",
        mutation=mutation,
    )


@mcp.tool(annotations=READ)
def ps_status() -> dict:
    """Read Photoshop version and active document without opening Photoshop."""
    return execute("return {connected:true,version:app.version,documentCount:app.documents.length,activeDocument:app.documents.length?docInfo(app.activeDocument):null,mcpVersion:" + quote(VERSION) + "};")


@mcp.tool(annotations=READ)
def ps_list_documents() -> dict:
    """List all open documents, exact IDs/names, pixel dimensions and saved state."""
    return execute("var a=[];for(var i=0;i<app.documents.length;i++)a.push(docInfo(app.documents[i]));return {documents:a};")


@mcp.tool(annotations=READ)
def ps_get_document_info(document_id: int, expected_name: str) -> dict:
    """Read document/layer tree without activating another document. Selection is read only for the active document."""
    return target(document_id, expected_name, r'''
function layers(xs){var out=[];for(var i=0;i<xs.length;i++){var l=xs[i],v={id:l.id,name:l.name,type:l.typename,visible:l.visible,opacity:l.opacity};if(l.typename==='LayerSet')v.children=layers(l.layers);else v.kind=String(l.kind);out.push(v);}return out;}
var v=docInfo(doc);v.layers=layers(doc.layers);v.activeLayerId=null;v.selection=null;
if(v.active){v.activeLayerId=doc.activeLayer.id;try{var b=doc.selection.bounds;v.selection=[b[0].as('px'),b[1].as('px'),b[2].as('px'),b[3].as('px')];}catch(noSelection){}}
return v;
''', activate=False, mutation=False)


@mcp.tool(annotations=WRITE)
def ps_create_document(name: str = "MCP Test", width: int = 800, height: int = 600, resolution: float = 72, transparent: bool = False) -> dict:
    """Create a new RGB/8 test or working document. Existing documents stay open."""
    if not name or not (1 <= width <= 16384 and 1 <= height <= 16384 and 1 <= resolution <= 1200):
        raise ValueError("Invalid name, dimensions (1–16384) or resolution (1–1200).")
    result = execute("var d=app.documents.add(UnitValue(" + quote(width) + ",'px'),UnitValue(" + quote(height) + ",'px')," + quote(resolution) + "," + quote(name) + ",NewDocumentMode.RGB," + ("DocumentFill.TRANSPARENT" if transparent else "DocumentFill.WHITE") + ");return docInfo(d);", mutation=True, track_session=True)
    session = result.pop("_ownerSession", None)
    if result.get("ok"):
        OWNED[result["value"]["id"]] = (result["value"]["name"], session)
    return result


@mcp.tool(annotations=WRITE)
def ps_activate_document(document_id: int, expected_name: str) -> dict:
    """Explicitly switch Photoshop to the specified document. Does not change content."""
    return execute("var d=findDoc(" + quote(document_id) + "," + quote(expected_name) + ");app.activeDocument=d;return docInfo(app.activeDocument);", mutation=True)


@mcp.tool(annotations=WRITE)
def ps_create_layer(document_id: int, expected_name: str, name: str = "MCP layer") -> dict:
    """Create and select a normal pixel layer in an explicitly verified document."""
    return target(document_id, expected_name, "var l=doc.artLayers.add();l.name=" + quote(name) + ";return {documentId:doc.id,layerId:l.id,name:l.name};")


@mcp.tool(annotations=WRITE)
def ps_select_rectangle(document_id: int, expected_name: str, left: int, top: int, right: int, bottom: int, feather: float = 0) -> dict:
    """Set an in-canvas rectangular selection in pixels; feather defaults to zero."""
    if not (0 <= left < right and 0 <= top < bottom and 0 <= feather <= 250):
        raise ValueError("Invalid rectangle or feather.")
    points = [[left, top], [right, top], [right, bottom], [left, bottom]]
    return target(document_id, expected_name, "if(" + quote(right) + ">doc.width.as('px')||" + quote(bottom) + ">doc.height.as('px'))throw Error('Selection exceeds canvas');doc.selection.select(" + quote(points) + ",SelectionType.REPLACE," + quote(feather) + ",false);return {documentId:doc.id,bounds:" + quote([left, top, right, bottom]) + "};")


@mcp.tool(annotations=WRITE)
def ps_deselect(document_id: int, expected_name: str) -> dict:
    """Clear the verified document's selection."""
    return target(document_id, expected_name, "doc.selection.deselect();return {documentId:doc.id,deselected:true};")


@mcp.tool(annotations=WRITE)
def ps_fill_selection(document_id: int, expected_name: str, layer_id: int, color: str = "#FF0000", opacity: float = 100) -> dict:
    """Fill the current selection on an explicit normal pixel layer; refuse no selection or a smart object."""
    if not re.fullmatch(r"#?[0-9A-Fa-f]{6}", color) or not (0 <= opacity <= 100):
        raise ValueError("Use a six-digit hex color and opacity 0–100.")
    return target(document_id, expected_name, "var l=findLayer(doc.layers," + quote(layer_id) + ");if(!l||l.typename!=='ArtLayer'||l.kind!==LayerKind.NORMAL)throw Error('Target is not a normal pixel layer');var b=doc.selection.bounds;doc.activeLayer=l;var c=new SolidColor();c.rgb.hexValue=" + quote(color.lstrip("#")) + ";doc.selection.fill(c,ColorBlendMode.NORMAL," + quote(opacity) + ",false);return {documentId:doc.id,layerId:l.id,filled:true};")


@mcp.tool(annotations=WRITE)
def ps_set_layer(document_id: int, expected_name: str, layer_id: int, name: str | None = None, visible: bool | None = None, opacity: float | None = None) -> dict:
    """Rename a layer or set visibility/opacity by exact layer ID."""
    if opacity is not None and not 0 <= opacity <= 100:
        raise ValueError("Opacity must be 0–100.")
    body = "var l=findLayer(doc.layers," + quote(layer_id) + ");if(!l)throw Error('Target layer missing');"
    for prop, value in (("name", name), ("visible", visible), ("opacity", opacity)):
        if value is not None:
            body += "l." + prop + "=" + quote(value) + ";"
    return target(document_id, expected_name, body + "return {documentId:doc.id,layerId:l.id,name:l.name,visible:l.visible,opacity:l.opacity};")


@mcp.tool(annotations=WRITE)
def ps_export_png(document_id: int, expected_name: str, output_path: str = "") -> dict:
    """Export a full-size PNG via a temporary duplicate. Never overwrite a file or save over the original; may briefly switch canvas."""
    destination = Path(output_path) if output_path else OUTPUT / ("export-" + uuid.uuid4().hex + ".png")
    if not destination.is_absolute() or destination.suffix.lower() != ".png":
        raise ValueError("Output must be an absolute .png path.")
    if destination.exists():
        raise ValueError("Output already exists; choose a new path.")
    destination.parent.mkdir(parents=True, exist_ok=True)
    return target(document_id, expected_name,
        "var f=new File(" + quote(str(destination)) + ");if(f.exists)throw Error('Output already exists');var copy=null;try{copy=doc.duplicate('MCP export temporary',false);app.activeDocument=copy;if(copy.mode!==DocumentMode.RGB)throw Error('PNG export requires RGB; original is never converted');copy.saveAs(f,new PNGSaveOptions(),true,Extension.LOWERCASE);return {path:f.fsName,width:copy.width.as('px'),height:copy.height.as('px'),originalUnchanged:true};}finally{if(copy){app.activeDocument=copy;copy.close(SaveOptions.DONOTSAVECHANGES);}}")


@mcp.tool(annotations=ToolAnnotations(readOnlyHint=False, destructiveHint=True, openWorldHint=True))
def ps_execute_script(document_id: int, expected_name: str, script: str, activate_target: bool = False) -> dict:
    """Advanced ExtendScript body: `doc` is the verified target; explicitly enable activation for DOM writes. Return JSON-serializable data. Scripts can alter content/files; never retry unknown outcomes. No UI/screen-flow guarantee."""
    if not script.strip() or len(script) > 256_000:
        raise ValueError("Script must contain 1–256000 characters.")
    return target(document_id, expected_name, "return (function(){" + script + "})();", activate=activate_target)


@mcp.tool(annotations=WRITE)
def ps_close_test_document(document_id: int, expected_name: str) -> dict:
    """Discard only a document created by this MCP process. Refuse all pre-existing/user documents."""
    owner = OWNED.get(document_id)
    if owner is None or owner[0] != expected_name:
        raise ValueError("Only documents created by this MCP process may be closed by this tool.")
    result = execute("var d=findDoc(" + quote(document_id) + "," + quote(expected_name) + ");app.activeDocument=d;d.close(SaveOptions.DONOTSAVECHANGES);return {closedDocumentId:" + quote(document_id) + "};", mutation=True, expected_session=owner[1])
    if result.get("ok"):
        OWNED.pop(document_id, None)
    return result


if __name__ == "__main__":
    mcp.run(transport="stdio")
