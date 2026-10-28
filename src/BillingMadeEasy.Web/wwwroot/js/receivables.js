// Receivables: size the ageing bar from each bucket's share (the CSP allows CSSOM, not inline styles).
(function () {
    'use strict';
    document.querySelectorAll('[data-share]').forEach(function (el) {
        el.style.flexBasis = el.getAttribute('data-share') + '%';
    });
})();
