from pathlib import Path
r=Path(__file__).resolve().parents[1]
p=r/'web/app.js';s=p.read_text('utf-8')
s=s.replace('const plan = message.plan, fullImage', 'const plan = message.plan, fullImage')
s=s.replace('smartOutpaintInFlight || message.smartOutpaint === true','smartOutpaintInFlight || message.smartOutpaint === true || message.plan?.smartOutpaint === true')
s=s.replace('  function refreshModel() {','''  function isFlowith() { return settings.generationChannel === 'flowith'; }
  function refreshModel() {
    if(isFlowith()) {
      const list=window.aiFillFlowith?.models() || [];
      $('model').replaceChildren();
      for(const m of list) $('model').add(new Option('Flowith · '+(m.title || m.id),m.id));
      if(!list.some(m=>m.id===settings.flowithModel)) $('model').add(new Option('Flowith · '+(settings.flowithModel || '请在设置中选模型'),settings.flowithModel || ''));
      $('model').value=settings.flowithModel || ''; $('model').title='Flowith 官方 Cowork · '+(settings.flowithModel || '');
      $('resolution').replaceChildren();
      const m=list.find(m=>m.id===settings.flowithModel);
      for(const size of m?.supportedImageSizes?.length ? m.supportedImageSizes : [settings.flowithSize || '2k']) $('resolution').add(new Option(size.toUpperCase(),size));
      $('resolution').value=settings.flowithSize || '2k'; $('color-preset').value=settings.colorPreset || 'none';
      if(window.aiFillSelects)window.aiFillSelects.sync(); return;
    }
    if(!$('model').querySelector('option[value="custom"]')) {
      $('model').replaceChildren(); for(const m of models)$('model').add(new Option(m.label,m.id)); $('model').add(new Option('自定义模型','custom'));
    }
    if(!$('resolution').querySelector('option[value="auto"]')) {
      $('resolution').replaceChildren(); for(const [value,label] of [['auto','自动清晰度'],['2K','请求 2K'],['4K','请求 4K'],['default','平台默认']]) $('resolution').add(new Option(label,value));
    }''')
s=s.replace("settings = await request('select-model', { model });", "settings = await request(isFlowith()?'flowith-settings':'select-model', isFlowith()?{flowithModel:model}:{ model });")
s=s.replace("settings = await request('select-resolution', { resolution: $('resolution').value });", "settings = await request(isFlowith()?'flowith-settings':'select-resolution', isFlowith()?{flowithSize:$('resolution').value}:{ resolution: $('resolution').value });")
s=s.replace("$('apiKey').value = key; $('error').hidden = true; matchPreset(); expand(true);", "$('apiKey').value = key; $('error').hidden = true; matchPreset(); window.aiFillFlowith?.open(settings); expand(true);")
s=s.replace("await request('settings', { settings: next", "window.aiFillFlowith?.save(next);\n      await request('settings', { settings: next")
s=s.replace("if (!settings.baseUrl || !settings.imageModel)","if (isFlowith() ? !settings.flowithModel : (!settings.baseUrl || !settings.imageModel))")
s=s.replace("      fields.some(id =>", "      (window.aiFillFlowith?.dirty(settings) || false) ||\n      fields.some(id =>")
s=s.replace("    if (!key) status(","    if (!key && !isFlowith()) status(")
needle="  if (native) request('init')"
s=s.replace(needle,"""  window.aiFillChannelBridge={request,settings:()=>settings,refresh:refreshModel};
  if (native) request('init')""")
p.write_text(s,'utf-8')
p=r/'web/index.html';s=p.read_text('utf-8');s=s.replace('<script src="app.js"></script>','<script src="app.js"></script><script src="flowith-channel.js"></script>');assert 'flowith-channel.js' in s;p.write_text(s,'utf-8')
