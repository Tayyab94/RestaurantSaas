// Light and dark theme, stored in localStorage (works in the browser and in the MAUI WebView).
window.rsTheme = {
  get: function () {
    var theme = 'light';
    try { theme = localStorage.getItem('rs-theme') || 'light'; } catch (e) { }
    document.documentElement.setAttribute('data-bs-theme', theme);
    return theme;
  },
  set: function (theme) {
    try { localStorage.setItem('rs-theme', theme); } catch (e) { }
    document.documentElement.setAttribute('data-bs-theme', theme);
  }
};

// Apply the stored theme as early as possible to avoid a light flash.
(function () { try { window.rsTheme.get(); } catch (e) { } })();

// Sign-out after inactivity: tells the IdleGuard component when the user does something (at most every 15 seconds).
window.rsIdle = {
  _ref: null,
  _last: 0,
  _handler: null,
  _events: ['mousemove', 'keydown', 'click', 'touchstart', 'scroll'],
  start: function (ref) {
    this.stop();
    var self = this;
    this._ref = ref;
    this._handler = function () {
      var now = Date.now();
      if (now - self._last < 15000) { return; }
      self._last = now;
      if (self._ref) { self._ref.invokeMethodAsync('Activity').catch(function () { }); }
    };
    this._events.forEach(function (e) { document.addEventListener(e, self._handler, { passive: true }); });
  },
  stop: function () {
    var self = this;
    if (this._handler) {
      this._events.forEach(function (e) { document.removeEventListener(e, self._handler); });
    }
    this._handler = null;
    this._ref = null;
  }
};

// M10 printing: a slip is drawn on a canvas, so English and Urdu are shaped by the browser.
window.rsPrint = (function () {
  var FAMILY = "'Segoe UI', Arial, 'Noto Nastaliq Urdu', sans-serif";
  var MARGIN = 6;

  function loadImage(src) {
    return new Promise(function (resolve) {
      var image = new Image();
      image.onload = function () { resolve(image); };
      image.onerror = function () { resolve(null); };
      image.src = src;
    });
  }

  function font(size, bold) { return (bold ? 'bold ' : '') + size + 'px ' + FAMILY; }

  function wrap(context, text, max) {
    var rows = [];
    String(text).split(/\r?\n/).forEach(function (part) {
      var row = '';
      part.split(' ').forEach(function (word) {
        var next = row ? row + ' ' + word : word;
        if (row && context.measureText(next).width > max) { rows.push(row); row = word; } else { row = next; }
      });
      rows.push(row);
    });
    return rows;
  }

  async function draw(slip, width) {
    var rtl = slip.rightToLeft;
    var factor = rtl ? 1.75 : 1.3;
    var canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = 8000;
    var c = canvas.getContext('2d');
    c.fillStyle = '#fff';
    c.fillRect(0, 0, width, canvas.height);
    c.fillStyle = '#000';
    c.strokeStyle = '#000';
    c.textBaseline = 'middle';
    c.direction = rtl ? 'rtl' : 'ltr';
    var left = MARGIN, right = width - MARGIN, inner = right - left;
    var y = 10;

    // Text at the start (reading side) and end of a row.
    function startX(indent) { return rtl ? right - indent : left + indent; }
    function put(text, x, middle, align) { c.textAlign = align; c.fillText(text, x, middle); }

    for (var i = 0; i < slip.lines.length; i++) {
      var line = slip.lines[i];

      if (line.kind === 'space') { y += line.size; continue; }

      if (line.kind === 'rule') {
        c.setLineDash([]);
        if (line.text === 'dash') {
          c.lineWidth = 2; c.setLineDash([7, 5]);
          c.beginPath(); c.moveTo(left, y + 7); c.lineTo(right, y + 7); c.stroke();
          c.setLineDash([]); y += 14;
        } else if (line.text === 'double') {
          c.fillRect(left, y + 4, inner, 2); c.fillRect(left, y + 10, inner, 2); y += 18;
        } else {
          c.fillRect(left, y + 4, inner, 3); y += 12;
        }
        continue;
      }

      if (line.kind === 'image') {
        var image = await loadImage(line.text);
        if (image) {
          var scale = Math.min(1, (inner * 0.55) / image.width, 150 / image.height);
          var w = image.width * scale, h = image.height * scale;
          c.drawImage(image, (width - w) / 2, y, w, h);
          y += h + 8;
        }
        continue;
      }

      if (line.kind === 'banner') {
        var size = line.size;
        c.font = font(size, true);
        while (size > 16 && c.measureText(line.text).width > inner - 24) { size -= 2; c.font = font(size, true); }
        var bh = Math.round(size * (rtl ? 1.7 : 1.35)) + 14;
        c.fillRect(left, y, inner, bh);
        c.fillStyle = '#fff';
        put(line.text, width / 2, y + bh / 2, 'center');
        c.fillStyle = '#000';
        y += bh;
        continue;
      }

      if (line.kind === 'box') {
        c.font = font(line.size, true);
        var boxH = Math.round(line.size * (rtl ? 1.7 : 1.35)) + 18;
        c.lineWidth = 3;
        c.setLineDash([]);
        c.strokeRect(left + 1.5, y + 1.5, inner - 3, boxH - 3);
        var middle = y + boxH / 2;
        put(line.text, startX(12), middle, rtl ? 'right' : 'left');
        put(line.right || '', rtl ? left + 12 : right - 12, middle, rtl ? 'left' : 'right');
        y += boxH;
        continue;
      }

      // text
      c.font = font(line.size, line.bold);
      var lineH = Math.round(line.size * factor) + 3;
      var leadW = 0;
      if (line.lead) {
        c.font = font(line.size, true);
        leadW = Math.max(line.size >= 30 ? 64 : 56, c.measureText(line.lead).width + 14);
        c.font = font(line.size, line.bold);
      }
      var rightW = line.right ? c.measureText(line.right).width + 18 : 0;
      var textStart = line.indent + leadW;
      var rows = wrap(c, line.text, inner - textStart - rightW);

      rows.forEach(function (row, index) {
        var middle = y + lineH / 2;
        if (line.center) {
          put(row, width / 2, middle, 'center');
        } else {
          put(row, startX(textStart), middle, rtl ? 'right' : 'left');
        }
        if (index === 0 && line.lead) {
          c.font = font(line.size, true);
          put(line.lead, startX(line.indent), middle, rtl ? 'right' : 'left');
          c.font = font(line.size, line.bold);
        }
        if (index === 0 && line.right) {
          put(line.right, rtl ? left : right, middle, rtl ? 'left' : 'right');
        }
        y += lineH;
      });
    }

    var result = document.createElement('canvas');
    result.width = width;
    result.height = Math.min(Math.ceil(y + 12), canvas.height);
    result.getContext('2d').drawImage(canvas, 0, 0);
    return result;
  }

  return {
    // One bit per pixel, 1 = black, rows of width / 8 bytes.
    raster: async function (slip, width) {
      var canvas = await draw(slip, width);
      var pixels = canvas.getContext('2d').getImageData(0, 0, width, canvas.height).data;
      var bytes = new Uint8Array((width / 8) * canvas.height);
      for (var y = 0; y < canvas.height; y++) {
        for (var x = 0; x < width; x++) {
          var p = (y * width + x) * 4;
          var light = 0.299 * pixels[p] + 0.587 * pixels[p + 1] + 0.114 * pixels[p + 2];
          if (light < 170) { bytes[y * (width / 8) + (x >> 3)] |= 0x80 >> (x % 8); }
        }
      }
      return bytes;
    },
    // Print dialog of the browser or WebView; "Save as PDF" / "Microsoft Print to PDF" gives the PDF.
    dialog: async function (slip, width) {
      var url = (await draw(slip, width)).toDataURL('image/png');
      var frame = document.createElement('iframe');
      frame.style.cssText = 'position:fixed;width:0;height:0;border:0;';
      document.body.appendChild(frame);
      var page = frame.contentWindow.document;
      page.open();
      page.write('<style>@page{margin:0}body{margin:0}img{width:72mm;display:block}</style><img src="' + url + '">');
      page.close();
      await new Promise(function (resolve) {
        var image = page.querySelector('img');
        if (image.complete) { resolve(); } else { image.onload = resolve; }
      });
      frame.contentWindow.focus();
      frame.contentWindow.print();
      setTimeout(function () { frame.remove(); }, 60000);
    }
  };
})();

// M12 reports: print the rendered report in a clean page ("Save as PDF" in the print dialog gives the PDF),
// and save a file the app has built (the Excel file).
window.rsReport = {
  print: function (elementId, title) {
    var source = document.getElementById(elementId);
    if (!source) { return; }
    var frame = document.createElement('iframe');
    frame.style.cssText = 'position:fixed;width:0;height:0;border:0;';
    document.body.appendChild(frame);
    var page = frame.contentWindow.document;
    page.open();
    page.write('<!doctype html><html><head><meta charset="utf-8"><title></title><style>' +
      '@page{margin:12mm}body{font-family:Segoe UI,Arial,sans-serif;font-size:12px;color:#000}' +
      'h1,h2,h3{margin:0 0 4px}.text-end{text-align:right}.fw-bold,.table-total td{font-weight:bold}' +
      'table{width:100%;border-collapse:collapse;margin-top:8px}th,td{padding:4px 6px;border-bottom:1px solid #999;text-align:left}' +
      'th.text-end,td.text-end{text-align:right}.no-print{display:none}</style></head><body></body></html>');
    page.close();
    page.title = title || 'Report';
    page.body.innerHTML = source.innerHTML;
    frame.contentWindow.focus();
    frame.contentWindow.print();
    setTimeout(function () { frame.remove(); }, 60000);
  },
  download: function (name, base64, mime) {
    var text = atob(base64);
    var bytes = new Uint8Array(text.length);
    for (var i = 0; i < text.length; i++) { bytes[i] = text.charCodeAt(i); }
    var url = URL.createObjectURL(new Blob([bytes], { type: mime }));
    var link = document.createElement('a');
    link.href = url;
    link.download = name;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(function () { URL.revokeObjectURL(url); }, 30000);
  }
};

// Alert sound for live notifications (no sound file). A browser plays sound only after the user touched the page.
window.rsLive = {
  _ctx: null,
  _hooked: false,
  _enabled: function () {
    try { return localStorage.getItem('rs-sound') !== 'off'; } catch (e) { return true; }
  },
  _unlock: function () {
    var Ctx = window.AudioContext || window.webkitAudioContext;
    if (!Ctx) { return null; }
    if (!this._ctx) { this._ctx = new Ctx(); }
    if (this._ctx.state === 'suspended') { this._ctx.resume(); }
    return this._ctx;
  },
  init: function () {
    var self = this;
    if (!this._hooked) {
      this._hooked = true;
      document.addEventListener('pointerdown', function () { self._unlock(); });
    }
    return this._enabled();
  },
  set: function (on) {
    try { localStorage.setItem('rs-sound', on ? 'on' : 'off'); } catch (e) { }
    if (on) { this._unlock(); this.beep(false); }
  },
  beep: function (high) {
    if (!this._enabled()) { return; }
    var ctx = this._unlock();
    if (!ctx || ctx.state !== 'running') { return; }
    var tones = high ? [880, 1175, 880] : [660, 880];
    tones.forEach(function (frequency, i) {
      var start = ctx.currentTime + i * 0.22;
      var oscillator = ctx.createOscillator();
      var gain = ctx.createGain();
      oscillator.frequency.value = frequency;
      gain.gain.setValueAtTime(0.4, start);
      gain.gain.exponentialRampToValueAtTime(0.001, start + 0.2);
      oscillator.connect(gain);
      gain.connect(ctx.destination);
      oscillator.start(start);
      oscillator.stop(start + 0.2);
    });
  }
};
