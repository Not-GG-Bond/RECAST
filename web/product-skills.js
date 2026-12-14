'use strict';
(() => {
  const definitions = Object.freeze({
    'remove-product': Object.freeze({name:'去除产品', description:'保留人物动作、食物与其它接触主体'}),
    'product-lighting': Object.freeze({name:'产品光影融合', description:'保持位置与结构，融合场景光照、反射和投影'}),
    'move-repair': Object.freeze({name:'移动修复', description:'先选技能保存原图，抠图移动后点击生成，补原位并融合新位置'})
  });
  const counts = new Map();
  const supports = id => Object.prototype.hasOwnProperty.call(definitions,id);
  const validCount = count => Number.isInteger(count) && count>=1 && count<=4;
  window.aiFillProductSkills = Object.freeze({
    supports,
    name: id => definitions[id]?.name || '',
    definitions: () => Object.entries(definitions).map(([id,value])=>({id,...value})),
    count: id => Object.prototype.hasOwnProperty.call(definitions,id) ? counts.get(id) || 2 : null,
    snapshot: () => Object.fromEntries(Object.keys(definitions).map(id=>[id,counts.get(id)||2])),
    restore(saved) {
      counts.clear();
      if (!saved || typeof saved!=='object' || Array.isArray(saved)) return;
      for (const id of Object.keys(definitions)) if (Object.prototype.hasOwnProperty.call(saved,id) && validCount(saved[id])) counts.set(id,saved[id]);
    },
    setCount(id,count) {
      if (!supports(id) || !validCount(count)) throw new Error('请选择 1、2、3 或 4 张。');
      counts.set(id,count);
      // This setter is the quantity button's explicit choice, including a
      // click on the default two. Draft restoration uses restore(), not here.
      if (typeof document!=='undefined') {
        const event=new Event('product-skill-count-change');event.productSkill=id;
        document.dispatchEvent(event);
      }
    }
  });
})();
