'use strict';
try { document.documentElement.dataset.ui = localStorage.getItem('recast-appearance') === 'classic' ? 'classic' : 'ios'; }
catch { document.documentElement.dataset.ui = 'ios'; }
try { document.documentElement.dataset.theme = localStorage.getItem('recast-theme') === 'light' ? 'light' : 'dark'; }
catch { document.documentElement.dataset.theme = 'dark'; }
