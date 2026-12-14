'use strict';
// Invert the exact frame mapping used for the API input. A provider may return
// a slightly different ratio; a second center crop would move every landmark.
function sourceCrop(plan, nativeWidth, nativeHeight) {
  let left = plan.left / plan.paddedWidth * nativeWidth, top = plan.top / plan.paddedHeight * nativeHeight;
  let width = plan.width / plan.paddedWidth * nativeWidth, height = plan.height / plan.paddedHeight * nativeHeight;
  return { left, top, width, height };
}
if (typeof module !== 'undefined') module.exports = { sourceCrop };
