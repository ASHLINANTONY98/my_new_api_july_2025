// Shared helpers for the Employee Profile pages (Emp_Profile_View + Emp_Report).
window.EP = (function () {
    'use strict';

    const esc = v => String(v ?? '').replace(/[&<>"']/g,
        c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

    const blank = v => v === null || v === undefined || String(v).trim() === '';

    // Dapper returns each row with ALL columns, including duplicate names (pin_code, post_office, residence).
    // JSON.parse silently drops the duplicates, so this small parser keeps them: the 2nd copy becomes KEY_2.
    // It also stops after the first value, so the stray "}" left by the {"RESP": strip is ignored.
    function parseJsonKeepDup(t) {
        let i = 0;
        const n = t.length;
        const ws = () => { while (i < n && ' \n\r\t'.indexOf(t[i]) > -1) i++; };

        function str() {
            if (t[i] !== '"') throw new Error('str');
            let j = i + 1;
            while (j < n && t[j] !== '"') {
                // a backslash escapes the next character, so skip both
                j += (t[j] === '\\') ? 2 : 1;
            }
            const s = JSON.parse(t.slice(i, j + 1));
            i = j + 1;
            return s;
        }

        function obj() {
            i++;
            const o = {};
            ws();
            if (t[i] === '}') { i++; return o; }
            for (;;) {
                ws();
                const k = str();
                ws();
                if (t[i] !== ':') throw new Error('colon');
                i++;
                const v = val();
                let key = k, c2 = 2;
                while (Object.hasOwn(o, key)) key = k + '_' + (c2++);
                o[key] = v;
                ws();
                if (t[i] === ',') { i++; continue; }
                if (t[i] === '}') { i++; return o; }
                throw new Error('obj');
            }
        }

        function arr() {
            i++;
            const a = [];
            ws();
            if (t[i] === ']') { i++; return a; }
            for (;;) {
                a.push(val());
                ws();
                if (t[i] === ',') { i++; continue; }
                if (t[i] === ']') { i++; return a; }
                throw new Error('arr');
            }
        }

        // numbers, true, false, null
        function scalar() {
            for (const w of ['true', 'false', 'null']) {
                if (t.startsWith(w, i)) { i += w.length; return JSON.parse(w); }
            }
            let j = i;
            while (j < n && '+-.eE0123456789'.indexOf(t[j]) > -1) j++;
            if (j === i) throw new Error('val');
            const num = JSON.parse(t.slice(i, j));
            i = j;
            return num;
        }

        function val() {
            ws();
            const c = t[i];
            if (c === '{') return obj();
            if (c === '[') return arr();
            if (c === '"') return str();
            return scalar();
        }

        return val();
    }

    // text from getAPIData -> array of row objects (or null)
    function parseResp(t) {
        if (blank(t)) return null;
        let o;
        try { o = parseJsonKeepDup(String(t)); }
        catch (e1) {
            try { o = JSON.parse(String(t).replace(/\}\s*$/, '')); } catch (e2) { return null; }
        }
        if (typeof o === 'string') { try { o = parseJsonKeepDup(o); } catch (e3) { return null; } }
        if (Array.isArray(o)) return o;
        if (o && typeof o === 'object') return Object.values(o).find(Array.isArray) || [o];
        return null;
    }

    async function callApi(getUrl, flag, indata) {
        const r = await fetch(getUrl + '?datas=' + encodeURIComponent(flag + '^' + indata), { credentials: 'same-origin' });
        return parseResp(await r.text());
    }

    // report pages: the server decrypts the signed link token and builds the proc input itself,
    // so the browser can never change the employee or the dates
    async function callReport(reportUrl, token, flag) {
        const r = await fetch(reportUrl + '?t=' + encodeURIComponent(token) + '&flag=' + encodeURIComponent(flag), { credentials: 'same-origin' });
        return parseResp(await r.text());
    }

    // "17-Dec-2026 03:45 PM" for the Date & Time on printed pages
    function nowText() {
        const d = new Date();
        const mon = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][d.getMonth()];
        const h = d.getHours() % 12 || 12;
        const pad = n => String(n).padStart(2, '0');
        return pad(d.getDate()) + '-' + mon + '-' + d.getFullYear() + ' ' + pad(h) + ':' + pad(d.getMinutes()) +
               ' ' + (d.getHours() >= 12 ? 'PM' : 'AM');
    }

    // Ctrl+P / Print: hide everything on the page except the block we want to print, and let it flow
    // over as many pages as it needs (the rules for these classes are in empprofile-print.css)
    function initPrint(selector, onBefore) {
        const hidden = [];
        const reset = [];
        const skip = ['SCRIPT', 'STYLE', 'LINK'];

        window.addEventListener('beforeprint', () => {
            if (onBefore) onBefore();
            let node = document.querySelector(selector);
            while (node && node.parentElement && node !== document.body) {
                const parent = node.parentElement;
                Array.from(parent.children).forEach(sib => {
                    if (sib !== node && !skip.includes(sib.tagName)) { sib.classList.add('ep-print-hide'); hidden.push(sib); }
                });
                if (parent !== document.body) { parent.classList.add('ep-print-reset'); reset.push(parent); }
                node = parent;
            }
        });

        window.addEventListener('afterprint', () => {
            hidden.forEach(e => e.classList.remove('ep-print-hide'));
            reset.forEach(e => e.classList.remove('ep-print-reset'));
            hidden.length = 0;
            reset.length = 0;
        });
    }

    return { esc, blank, parseResp, callApi, callReport, initPrint, nowText };
})();
