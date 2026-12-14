'use strict';
// Pure, bounded analysis only. No Photoshop, image decoding, or host bridge.
importScripts('patch-match.js');
self.onmessage = ({data}) => {
  const {id, operation, args} = data;
  try {
    if (!['register', 'globalCast'].includes(operation)) throw new Error('Invalid analysis operation');
    self.postMessage({id, result:patchMatch[operation](...args)});
  } catch (error) { self.postMessage({id, error:String(error?.message || error)}); }
};
