from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
suites = '''settings_initialization taskbar_init_merge product_skill_draft count_draft
flowith_billing_mode_ui flowith_recovery_status api_response_recovery_ui
batch_selection_lifecycle canvas_geometry_guards chat_reference_pins generation_crop_lifecycle
native_properties_polling native_properties_transport properties_controller properties_safety
selection_transition selection_context edit_context fill_math image_geometry patch_match smart_outpaint_compose'''.split()
files = ['test_'+name+'.js' for name in suites] + ['recast_interactions.js']
for filename in files:
    subprocess.run(['node', root/'tests'/filename], cwd=root, check=True)
print('Passed:', len(files), 'offline JS suites')
