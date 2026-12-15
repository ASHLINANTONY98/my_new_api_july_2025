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

    return { esc, blank, parseResp, callApi };
})();
