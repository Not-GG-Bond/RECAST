'use strict';
// Fixed cards reserve their displayed number. Ordinary draft images occupy the
// remaining slots; the native host loads fixed originals by their stored file.
function chatDraftReferences(files, fixed) {
  const result = fixed.map(file => ({ ...file, pinned: true }));
  let number = 1;
  for (const file of files) {
    while (fixed.some(item => item.mentionId === number)) number++;
    result.push({ ...file, draftFile: file, mentionId: number++ });
  }
  return result.sort((a, b) => a.mentionId - b.mentionId);
}
function chatReferenceMapping(previous, next) {
  const mapping = {};
  for (const file of previous) {
    const match = file.pinned ? next.find(item => item.referenceFile === file.referenceFile) : next.find(item => item.draftFile === file.draftFile || (file.source === 'canvas' && item.source === 'canvas'));
    mapping[file.mentionId] = match ? match.mentionId : null;
  }
  return mapping;
}
