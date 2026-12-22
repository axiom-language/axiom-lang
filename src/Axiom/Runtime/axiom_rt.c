/*
 * AXIOM standard library runtime (compiled once by clang and linked into every
 * AXIOM executable / DLL). Values crossing the LLVM boundary use uniform
 * 64-bit machine words; dynamic containers and boxed values are heap pointers.
 */
#include <stdint.h>
#include <stdlib.h>
#include <stdio.h>
#include <string.h>
#include <math.h>
#include <float.h>
#include <limits.h>

#define AXM_EXPORT __declspec(dllexport)

typedef struct { int64_t len; int64_t cap; int64_t* data; } AxVec;
typedef struct { int64_t len; int64_t cap; int64_t* data; void* cmp; } AxSet;
typedef struct { int64_t k; int64_t v; } AxEntry;
typedef struct { int64_t len; int64_t cap; AxEntry* data; void* cmp; } AxMap;
typedef struct AxCons { int64_t head; struct AxCons* tail; } AxCons;
typedef struct { int64_t len; int64_t* data; } AxTuple;
typedef struct { int64_t tag; int64_t val; } AxRes;

AXM_EXPORT void* axm_opt_some(int64_t word);
AXM_EXPORT int64_t axm_opt_get(void* box);
AXM_EXPORT void* axm_vec_new(int64_t cap);
AXM_EXPORT void axm_vec_push(void* vec, int64_t word);
AXM_EXPORT void* axm_map_new(void* cmp);
AXM_EXPORT void* axm_vec_new(int64_t cap);

AXM_EXPORT void axm_trap(const char* msg) {
    if (msg) {
        fprintf(stderr, "trap: %s\n", msg);
    } else {
        fprintf(stderr, "trap\n");
    }
    fflush(NULL);
    exit(1);
}

AXM_EXPORT void* axm_alloc(int64_t bytes) {
    if (bytes < 0) axm_trap("negative allocation size");
    size_t n = (size_t)(bytes > 0 ? bytes : 1);
    void* p = calloc(1, n);
    if (!p) axm_trap("out of memory");
    return p;
}

AXM_EXPORT void* axm_realloc(void* p, int64_t bytes) {
    if (bytes < 0) axm_trap("negative reallocation size");
    size_t n = (size_t)(bytes > 0 ? bytes : 1);
    void* q = realloc(p, n);
    if (!q) axm_trap("out of memory");
    return q;
}

/* ------------------------------------------------------------------ */
/* String builder                                                      */
/* ------------------------------------------------------------------ */

typedef struct {
    char* buf;
    int64_t len;
    int64_t cap;
} AxSb;

static void sb_reserve(AxSb* sb, int64_t extra) {
    int64_t need = sb->len + extra + 1;
    if (need <= sb->cap) return;
    int64_t cap = sb->cap ? sb->cap : 32;
    while (cap < need) cap *= 2;
    sb->buf = (char*)axm_realloc(sb->buf, cap);
    sb->cap = cap;
}

AXM_EXPORT void* axm_sb_new(void) {
    AxSb* sb = (AxSb*)axm_alloc(sizeof(AxSb));
    sb->buf = NULL;
    sb->len = 0;
    sb->cap = 0;
    sb_reserve(sb, 16);
    sb->buf[0] = 0;
    return sb;
}

AXM_EXPORT void axm_sb_add_str(void* p, const char* s) {
    if (!p) return;
    if (!s) s = "";
    AxSb* sb = (AxSb*)p;
    int64_t n = (int64_t)strlen(s);
    sb_reserve(sb, n);
    memcpy(sb->buf + sb->len, s, (size_t)n);
    sb->len += n;
    sb->buf[sb->len] = 0;
}

/* Append n raw bytes (used for UTF-8 encoded code points). */
static void sb_add_bytes(AxSb* sb, const char* data, int64_t n) {
    sb_reserve(sb, n);
    memcpy(sb->buf + sb->len, data, (size_t)n);
    sb->len += n;
    sb->buf[sb->len] = 0;
}

static int utf8_encode(int32_t cp, char out[4]) {
    uint32_t c = (uint32_t)cp;
    if (c <= 0x7F) {
        out[0] = (char)c;
        return 1;
    } else if (c <= 0x7FF) {
        out[0] = (char)(0xC0 | (c >> 6));
        out[1] = (char)(0x80 | (c & 0x3F));
        return 2;
    } else if (c <= 0xFFFF) {
        out[0] = (char)(0xE0 | (c >> 12));
        out[1] = (char)(0x80 | ((c >> 6) & 0x3F));
        out[2] = (char)(0x80 | (c & 0x3F));
        return 3;
    } else if (c <= 0x10FFFF) {
        out[0] = (char)(0xF0 | (c >> 18));
        out[1] = (char)(0x80 | ((c >> 12) & 0x3F));
        out[2] = (char)(0x80 | ((c >> 6) & 0x3F));
        out[3] = (char)(0x80 | (c & 0x3F));
        return 4;
    }
    return 0;
}

AXM_EXPORT void axm_sb_add_char(void* p, int32_t cp) {
    AxSb* sb = (AxSb*)p;
    char tmp[4];
    int n = utf8_encode(cp, tmp);
    if (n > 0) sb_add_bytes(sb, tmp, n);
}

AXM_EXPORT void axm_sb_add_i64(void* p, int64_t x) {
    char tmp[32];
    snprintf(tmp, sizeof(tmp), "%lld", (long long)x);
    axm_sb_add_str(p, tmp);
}

AXM_EXPORT const char* axm_sb_finish(void* p) {
    AxSb* sb = (AxSb*)p;
    if (!sb->buf) sb_reserve(sb, 0);
    sb->buf[sb->len] = 0;
    return sb->buf;
}

/* ------------------------------------------------------------------ */
/* UTF-8 string helpers                                                */
/* ------------------------------------------------------------------ */

static int utf8_decode(const char* s, int64_t len, int64_t* pos, int32_t* out) {
    unsigned char c = (unsigned char)s[*pos];
    if (c < 0x80) {
        *out = c;
        *pos += 1;
        return 1;
    }
    int32_t cp = 0;
    int need = 0;
    if ((c & 0xE0) == 0xC0) { cp = c & 0x1F; need = 1; }
    else if ((c & 0xF0) == 0xE0) { cp = c & 0x0F; need = 2; }
    else if ((c & 0xF8) == 0xF0) { cp = c & 0x07; need = 3; }
    else { cp = c; need = 0; }
    int64_t p = *pos + 1;
    for (int i = 0; i < need && p < len; ++i) {
        unsigned char cc = (unsigned char)s[p];
        if ((cc & 0xC0) != 0x80) { *out = cp; *pos += 1; return 0; }
        cp = (cp << 6) | (cc & 0x3F);
        ++p;
    }
    *out = cp;
    *pos = p;
    return 1;
}

AXM_EXPORT int64_t axm_str_len_bytes(const char* s) {
    return s ? (int64_t)strlen(s) : 0;
}

AXM_EXPORT int64_t axm_str_len(const char* s) {
    if (!s) return 0;
    int64_t len = (int64_t)strlen(s);
    int64_t pos = 0;
    int64_t count = 0;
    while (pos < len) {
        int32_t cp;
        utf8_decode(s, len, &pos, &cp);
        ++count;
    }
    return count;
}

static int64_t utf8_byte_offset(const char* s, int64_t cpIndex, int64_t* outCount) {
    int64_t len = s ? (int64_t)strlen(s) : 0;
    int64_t pos = 0;
    int64_t count = 0;
    while (pos < len && count < cpIndex) {
        int32_t cp;
        utf8_decode(s, len, &pos, &cp);
        ++count;
    }
    if (outCount) *outCount = count;
    return pos;
}

AXM_EXPORT const char* axm_str_dup(const char* s) {
    if (!s) return "";
    int64_t n = (int64_t)strlen(s);
    char* p = (char*)axm_alloc(n + 1);
    memcpy(p, s, (size_t)n);
    p[n] = 0;
    return p;
}

AXM_EXPORT const char* axm_str_concat(const char* a, const char* b) {
    if (!a) a = "";
    if (!b) b = "";
    int64_t na = (int64_t)strlen(a);
    int64_t nb = (int64_t)strlen(b);
    char* p = (char*)axm_alloc(na + nb + 1);
    memcpy(p, a, (size_t)na);
    memcpy(p + na, b, (size_t)nb);
    p[na + nb] = 0;
    return p;
}

AXM_EXPORT int32_t axm_str_at(const char* s, int64_t index) {
    if (!s) s = "";
    if (index < 0) axm_trap("at: string index out of bounds");
    int64_t actual = 0;
    int64_t len = (int64_t)strlen(s);
    int64_t pos = utf8_byte_offset(s, index, &actual);
    if (actual != index || pos >= len) axm_trap("at: string index out of bounds");
    int32_t cp;
    utf8_decode(s, len, &pos, &cp);
    return cp;
}

AXM_EXPORT void* axm_str_get_opt(const char* s, int64_t index) {
    if (!s) s = "";
    if (index < 0) return NULL;
    int64_t actual = 0;
    int64_t len = (int64_t)strlen(s);
    int64_t pos = utf8_byte_offset(s, index, &actual);
    if (actual != index || pos >= len) return NULL;
    int32_t cp;
    utf8_decode(s, len, &pos, &cp);
    return axm_opt_some((int64_t)(uint32_t)cp);
}

AXM_EXPORT const char* axm_str_slice(const char* s, int64_t start, int64_t end) {
    if (!s) s = "";
    int64_t len = (int64_t)strlen(s);
    int64_t ncp = axm_str_len(s);
    if (start < 0 || end < start || end > ncp) axm_trap("slice: string range out of bounds");
    int64_t b0 = utf8_byte_offset(s, start, NULL);
    int64_t b1 = utf8_byte_offset(s, end, NULL);
    if (b0 > len) b0 = len;
    if (b1 > len) b1 = len;
    int64_t n = b1 - b0;
    char* p = (char*)axm_alloc(n + 1);
    memcpy(p, s + b0, (size_t)n);
    p[n] = 0;
    return p;
}

AXM_EXPORT void* axm_str_find_opt(const char* hay, const char* needle) {
    /* returns boxed Opt Int (code point index) or NULL */
    if (!hay) hay = "";
    if (!needle) needle = "";
    int64_t nl = (int64_t)strlen(needle);
    if (nl == 0) return axm_opt_some(0);
    const char* p = strstr(hay, needle);
    if (!p) return NULL;
    int64_t byteOff = (int64_t)(p - hay);
    int64_t cp = 0, pos = 0, len = (int64_t)strlen(hay);
    while (pos < byteOff && pos < len) {
        int32_t c;
        utf8_decode(hay, len, &pos, &c);
        ++cp;
    }
    return axm_opt_some(cp);
}

AXM_EXPORT int64_t axm_str_starts_with(const char* s, const char* prefix) {
    if (!s) s = "";
    if (!prefix) prefix = "";
    size_t n = strlen(prefix);
    return strncmp(s, prefix, n) == 0 ? 1 : 0;
}

AXM_EXPORT int64_t axm_str_ends_with(const char* s, const char* suffix) {
    if (!s) s = "";
    if (!suffix) suffix = "";
    size_t ls = strlen(s);
    size_t lp = strlen(suffix);
    if (lp > ls) return 0;
    return memcmp(s + ls - lp, suffix, lp) == 0 ? 1 : 0;
}

static int is_unicode_space(int32_t cp) {
    if (cp == 0x20 || (cp >= 0x09 && cp <= 0x0D)) return 1;
    if (cp == 0x85 || cp == 0xA0 || cp == 0x1680) return 1;
    if (cp >= 0x2000 && cp <= 0x200A) return 1;
    if (cp == 0x2028 || cp == 0x2029 || cp == 0x202F || cp == 0x205F || cp == 0x3000) return 1;
    return 0;
}

AXM_EXPORT const char* axm_str_trim(const char* s) {
    if (!s) return "";
    int64_t len = (int64_t)strlen(s);
    int64_t start = 0;
    while (start < len) {
        int64_t p = start;
        int32_t cp;
        utf8_decode(s, len, &p, &cp);
        if (!is_unicode_space(cp)) break;
        start = p;
    }
    int64_t end = len;
    /* scan backward code points */
    while (end > start) {
        int64_t q = start;
        int64_t lastStart = start;
        int32_t cp = 0;
        while (q < end) {
            lastStart = q;
            utf8_decode(s, len, &q, &cp);
            if (q > end) break;
        }
        if (q != end) break;
        if (!is_unicode_space(cp)) break;
        end = lastStart;
    }
    int64_t n = end - start;
    if (n <= 0) return axm_str_dup("");
    char* p = (char*)axm_alloc(n + 1);
    memcpy(p, s + start, (size_t)n);
    p[n] = 0;
    return p;
}

AXM_EXPORT void* axm_str_split(const char* s, const char* sep) {
    if (!s) s = "";
    if (!sep) sep = "";
    int64_t sl = (int64_t)strlen(sep);
    if (sl == 0) axm_trap("split: empty separator");
    AxVec* res = (AxVec*)axm_vec_new(0);
    const char* p = s;
    for (;;) {
        const char* q = strstr(p, sep);
        int64_t n = q ? (int64_t)(q - p) : (int64_t)strlen(p);
        char* part = (char*)axm_alloc(n + 1);
        memcpy(part, p, (size_t)n);
        part[n] = 0;
        axm_vec_push(res, (int64_t)(uintptr_t)part);
        if (!q) break;
        p = q + sl;
    }
    return res;
}

AXM_EXPORT const char* axm_str_join(const char* sep, void* vec) {
    if (!sep) sep = "";
    AxVec* v = (AxVec*)vec;
    AxSb* sb = (AxSb*)axm_sb_new();
    for (int64_t i = 0; i < v->len; ++i) {
        if (i > 0) axm_sb_add_str(sb, sep);
        const char* item = (const char*)(uintptr_t)v->data[i];
        if (item) axm_sb_add_str(sb, item);
    }
    return axm_sb_finish(sb);
}

AXM_EXPORT void* axm_parse_int_opt(const char* s) {
    if (!s) return NULL;
    const char* p = s;
    if (*p == '+' || *p == '-') ++p;
    if (*p == 0) return NULL;
    for (const char* q = p; *q; ++q) {
        if (*q < '0' || *q > '9') return NULL;
    }
    /* accumulate with overflow detection (i64 backend Int) */
    int neg = (*s == '-');
    uint64_t acc = 0;
    uint64_t limit = neg ? 9223372036854775808ULL : 9223372036854775807ULL;
    for (const char* q = p; *q; ++q) {
        uint64_t d = (uint64_t)(*q - '0');
        if (acc > (limit - d) / 10) return NULL;
        acc = acc * 10 + d;
    }
    int64_t val = neg ? (int64_t)(0 - acc) : (int64_t)acc;
    return axm_opt_some(val);
}

AXM_EXPORT void* axm_parse_f64_opt(const char* s) {
    if (!s) return NULL;
    int64_t len = (int64_t)strlen(s);
    if (len == 0) return NULL;
    if (s[0] == ' ' || s[0] == '\t' || s[0] == '\n' || s[0] == '\r' || s[0] == '\v' || s[0] == '\f') return NULL;
    char* endp = NULL;
    double v = strtod(s, &endp);
    if (!endp || *endp != 0) return NULL;
    int64_t bits;
    memcpy(&bits, &v, sizeof(bits));
    return axm_opt_some(bits);
}

AXM_EXPORT int64_t axm_ord(int32_t cp) { return (int64_t)(uint32_t)cp; }

AXM_EXPORT int32_t axm_chr(int64_t cp) {
    if (cp < 0 || cp > 0x10FFFF || (cp >= 0xD800 && cp <= 0xDFFF)) axm_trap("chr: invalid Unicode scalar value");
    return (int32_t)cp;
}

/* ------------------------------------------------------------------ */
/* Canonical scalar formatting                                         */
/* ------------------------------------------------------------------ */

static void format_f64(double x, char* out, size_t cap) {
    if (isnan(x)) { snprintf(out, cap, "nan"); return; }
    if (isinf(x)) { snprintf(out, cap, "%s", signbit(x) ? "-inf" : "inf"); return; }
    if (x == 0.0) { snprintf(out, cap, "%s", signbit(x) ? "-0.0" : "0.0"); return; }
    char buf[64];
    for (int p = 1; p <= 17; ++p) {
        snprintf(buf, sizeof(buf), "%.*g", p, x);
        if (strtod(buf, NULL) == x) break;
    }
    if (!strchr(buf, '.') && !strchr(buf, 'e') && !strchr(buf, 'E')) {
        size_t n = strlen(buf);
        if (n + 2 < sizeof(buf)) { buf[n] = '.'; buf[n + 1] = '0'; buf[n + 2] = 0; }
    }
    snprintf(out, cap, "%s", buf);
}

AXM_EXPORT const char* axm_str_i64(int64_t x) {
    AxSb* sb = (AxSb*)axm_sb_new();
    axm_sb_add_i64(sb, x);
    return axm_sb_finish(sb);
}

AXM_EXPORT const char* axm_str_f64(double x) {
    char buf[64];
    format_f64(x, buf, sizeof(buf));
    return axm_str_dup(buf);
}

AXM_EXPORT const char* axm_str_f32(float xf) {
    double x = (double)xf;
    if (isnan(x)) return "nan";
    if (isinf(x)) return signbit(x) ? "-inf" : "inf";
    if (x == 0.0f) return signbit(x) ? "-0.0" : "0.0";
    char buf[64];
    for (int p = 1; p <= 9; ++p) {
        snprintf(buf, sizeof(buf), "%.*g", p, x);
        if (strtof(buf, NULL) == xf) break;
    }
    if (!strchr(buf, '.') && !strchr(buf, 'e') && !strchr(buf, 'E')) {
        size_t n = strlen(buf);
        if (n + 2 < sizeof(buf)) { buf[n] = '.'; buf[n + 1] = '0'; buf[n + 2] = 0; }
    }
    return axm_str_dup(buf);
}

AXM_EXPORT const char* axm_str_bool(int64_t b) {
    return b ? "true" : "false";
}

AXM_EXPORT const char* axm_str_char(int32_t cp) {
    char tmp[4];
    int n = utf8_encode(cp, tmp);
    char* p = (char*)axm_alloc(n + 1);
    memcpy(p, tmp, (size_t)n);
    p[n] = 0;
    return p;
}

AXM_EXPORT const char* axm_str_ordering(int32_t tag) {
    if (tag <= 0) return "Lt";
    if (tag == 1) return "Eq";
    return "Gt";
}

AXM_EXPORT const char* axm_fmt(const char* fmt, void* args_vec) {
    if (!fmt) fmt = "";
    AxVec* args = (AxVec*)args_vec;
    int64_t len = (int64_t)strlen(fmt);
    AxSb* sb = (AxSb*)axm_sb_new();
    int64_t argi = 0;
    int64_t i = 0;
    while (i < len) {
        char c = fmt[i];
        if (c == '{') {
            if (i + 1 < len && fmt[i + 1] == '{') { axm_sb_add_str(sb, "{"); i += 2; continue; }
            if (i + 1 < len && fmt[i + 1] == '}') {
                if (argi >= args->len) axm_trap("fmt: too few arguments");
                const char* a = (const char*)(uintptr_t)args->data[argi++];
                axm_sb_add_str(sb, a ? a : "");
                i += 2;
                continue;
            }
            axm_trap("fmt: invalid placeholder");
        } else if (c == '}') {
            if (i + 1 < len && fmt[i + 1] == '}') { axm_sb_add_str(sb, "}"); i += 2; continue; }
            axm_trap("fmt: unmatched '}'");
        } else {
            char tmp[2] = { c, 0 };
            axm_sb_add_str(sb, tmp);
            ++i;
        }
    }
    if (argi != args->len) axm_trap("fmt: too many arguments");
    return axm_sb_finish(sb);
}

AXM_EXPORT void axm_print_str(const char* s) { if (s) fputs(s, stdout); }
AXM_EXPORT void axm_eprint_str(const char* s) { if (s) fputs(s, stderr); }
AXM_EXPORT void axm_flush(void) { fflush(NULL); }

AXM_EXPORT void* axm_read_line_opt(void) {
    int64_t cap = 64, len = 0;
    char* buf = (char*)axm_alloc(cap);
    int c;
    int any = 0;
    while ((c = getchar()) != EOF) {
        any = 1;
        if (c == '\n') break;
        if (len + 2 >= cap) { cap *= 2; buf = (char*)axm_realloc(buf, cap); }
        buf[len++] = (char)c;
    }
    if (!any) return NULL;
    if (len > 0 && buf[len - 1] == '\r') --len;
    buf[len] = 0;
    return axm_opt_some((int64_t)(uintptr_t)buf);
}

static char* read_all_stdin(int64_t* outLen) {
    int64_t cap = 256, len = 0;
    char* buf = (char*)axm_alloc(cap);
    int c;
    while ((c = getchar()) != EOF) {
        if (len + 2 >= cap) { cap *= 2; buf = (char*)axm_realloc(buf, cap); }
        buf[len++] = (char)c;
    }
    buf[len] = 0;
    if (outLen) *outLen = len;
    return buf;
}

AXM_EXPORT const char* axm_read_all(void) {
    char* b = read_all_stdin(NULL);
    return b;
}

AXM_EXPORT void* axm_read_ints(void) {
    char* text = read_all_stdin(NULL);
    AxVec* v = (AxVec*)axm_vec_new(0);
    const char* p = text;
    while (*p) {
        while (*p && (*p == ' ' || *p == '\t' || *p == '\n' || *p == '\r' || *p == '\v' || *p == '\f')) ++p;
        if (!*p) break;
        const char* start = p;
        if (*p == '+' || *p == '-') ++p;
        if (!(*p >= '0' && *p <= '9')) axm_trap("read_ints: malformed integer token");
        while (*p >= '0' && *p <= '9') ++p;
        if (*p && !(*p == ' ' || *p == '\t' || *p == '\n' || *p == '\r' || *p == '\v' || *p == '\f')) axm_trap("read_ints: malformed integer token");
        int64_t n = (int64_t)(p - start);
        char tmp[64];
        if (n >= (int64_t)sizeof(tmp)) axm_trap("read_ints: integer token too long");
        memcpy(tmp, start, (size_t)n);
        tmp[n] = 0;
        void* opt = axm_parse_int_opt(tmp);
        if (!opt) axm_trap("read_ints: integer out of range");
        axm_vec_push(v, axm_opt_get(opt));
    }
    return v;
}

/* ------------------------------------------------------------------ */
/* Boxed Opt / Res / List / Tuple                                      */
/* ------------------------------------------------------------------ */

AXM_EXPORT void* axm_opt_some(int64_t word) {
    int64_t* box = (int64_t*)axm_alloc(sizeof(int64_t));
    *box = word;
    return box;
}

AXM_EXPORT int64_t axm_opt_get(void* box) {
    if (!box) axm_trap("Option is None");
    return *(int64_t*)box;
}

AXM_EXPORT int64_t axm_opt_is_some(void* box) {
    return box != NULL ? 1 : 0;
}

AXM_EXPORT void* axm_res_ok(int64_t word) {
    AxRes* r = (AxRes*)axm_alloc(sizeof(AxRes));
    r->tag = 0;
    r->val = word;
    return r;
}

AXM_EXPORT void* axm_res_err(int64_t word) {
    AxRes* r = (AxRes*)axm_alloc(sizeof(AxRes));
    r->tag = 1;
    r->val = word;
    return r;
}

AXM_EXPORT int64_t axm_res_tag(void* p) {
    if (!p) axm_trap("invalid Res value");
    return ((AxRes*)p)->tag;
}

AXM_EXPORT int64_t axm_res_val(void* p) {
    if (!p) axm_trap("invalid Res value");
    return ((AxRes*)p)->val;
}

AXM_EXPORT void* axm_list_cons(int64_t head, void* tail) {
    AxCons* c = (AxCons*)axm_alloc(sizeof(AxCons));
    c->head = head;
    c->tail = (AxCons*)tail;
    return c;
}

AXM_EXPORT int64_t axm_list_head(void* list) {
    if (!list) axm_trap("Nil has no head");
    return ((AxCons*)list)->head;
}

AXM_EXPORT void* axm_list_tail(void* list) {
    if (!list) axm_trap("Nil has no tail");
    return ((AxCons*)list)->tail;
}

AXM_EXPORT int64_t axm_list_len(void* list) {
    int64_t n = 0;
    AxCons* c = (AxCons*)list;
    while (c) { ++n; c = c->tail; }
    return n;
}

AXM_EXPORT int64_t axm_list_nth(void* list, int64_t index) {
    if (index < 0) axm_trap("at: list index out of bounds");
    AxCons* c = (AxCons*)list;
    int64_t i = 0;
    while (c && i < index) { c = c->tail; ++i; }
    if (!c) axm_trap("at: list index out of bounds");
    return c->head;
}

AXM_EXPORT void* axm_tuple_new(int64_t n) {
    if (n < 0) axm_trap("negative tuple size");
    AxTuple* t = (AxTuple*)axm_alloc(sizeof(AxTuple));
    t->len = n;
    t->data = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    return t;
}

AXM_EXPORT void axm_tuple_set(void* tup, int64_t i, int64_t word) {
    AxTuple* t = (AxTuple*)tup;
    if (!t || i < 0 || i >= t->len) axm_trap("tuple index out of bounds");
    t->data[i] = word;
}

AXM_EXPORT int64_t axm_tuple_get(void* tup, int64_t i) {
    AxTuple* t = (AxTuple*)tup;
    if (!t || i < 0 || i >= t->len) axm_trap("tuple index out of bounds");
    return t->data[i];
}

AXM_EXPORT int64_t axm_tuple_len(void* tup) {
    AxTuple* t = (AxTuple*)tup;
    return t ? t->len : 0;
}

/* ------------------------------------------------------------------ */
/* Dynamic Vec                                                         */
/* ------------------------------------------------------------------ */

AXM_EXPORT void* axm_vec_new(int64_t cap) {
    if (cap < 0) axm_trap("vec: negative capacity");
    AxVec* v = (AxVec*)axm_alloc(sizeof(AxVec));
    v->len = 0;
    v->cap = cap;
    v->data = cap > 0 ? (int64_t*)axm_alloc(cap * (int64_t)sizeof(int64_t)) : NULL;
    return v;
}

AXM_EXPORT void* axm_vec_fill(int64_t n, int64_t word) {
    if (n < 0) axm_trap("vec: negative length");
    AxVec* v = (AxVec*)axm_vec_new(n);
    for (int64_t i = 0; i < n; ++i) v->data[i] = word;
    v->len = n;
    return v;
}

AXM_EXPORT int64_t axm_vec_len(void* p) { return p ? ((AxVec*)p)->len : 0; }

AXM_EXPORT void axm_vec_reserve(void* p, int64_t need) {
    AxVec* v = (AxVec*)p;
    if (need <= v->cap) return;
    int64_t cap = v->cap ? v->cap : 4;
    while (cap < need) cap *= 2;
    v->data = (int64_t*)axm_realloc(v->data, cap * (int64_t)sizeof(int64_t));
    v->cap = cap;
}

AXM_EXPORT void axm_vec_push(void* p, int64_t word) {
    AxVec* v = (AxVec*)p;
    axm_vec_reserve(v, v->len + 1);
    v->data[v->len++] = word;
}

AXM_EXPORT int64_t axm_vec_at(void* p, int64_t i) {
    AxVec* v = (AxVec*)p;
    if (i < 0 || i >= v->len) axm_trap("at: index out of bounds");
    return v->data[i];
}

AXM_EXPORT void axm_vec_set(void* p, int64_t i, int64_t word) {
    AxVec* v = (AxVec*)p;
    if (i < 0 || i >= v->len) axm_trap("set!: index out of bounds");
    v->data[i] = word;
}

AXM_EXPORT void axm_vec_insert(void* p, int64_t i, int64_t word) {
    AxVec* v = (AxVec*)p;
    if (i < 0 || i > v->len) axm_trap("insert!: index out of bounds");
    axm_vec_reserve(v, v->len + 1);
    if (i < v->len) memmove(v->data + i + 1, v->data + i, (size_t)(v->len - i) * sizeof(int64_t));
    v->data[i] = word;
    v->len++;
}

AXM_EXPORT void axm_vec_erase(void* p, int64_t i) {
    AxVec* v = (AxVec*)p;
    if (i < 0 || i >= v->len) axm_trap("erase!: index out of bounds");
    if (i + 1 < v->len) memmove(v->data + i, v->data + i + 1, (size_t)(v->len - i - 1) * sizeof(int64_t));
    v->len--;
}

AXM_EXPORT void axm_vec_clear(void* p) { ((AxVec*)p)->len = 0; }

AXM_EXPORT void* axm_vec_get_opt(void* p, int64_t i) {
    AxVec* v = (AxVec*)p;
    if (i < 0 || i >= v->len) return NULL;
    return axm_opt_some(v->data[i]);
}

AXM_EXPORT void* axm_vec_pop_opt(void* p) {
    AxVec* v = (AxVec*)p;
    if (v->len == 0) return NULL;
    return axm_opt_some(v->data[--v->len]);
}

AXM_EXPORT void* axm_vec_slice(void* p, int64_t start, int64_t end) {
    AxVec* v = (AxVec*)p;
    if (start < 0 || end < start || end > v->len) axm_trap("slice: range out of bounds");
    AxVec* r = (AxVec*)axm_vec_new(end - start);
    for (int64_t i = start; i < end; ++i) r->data[r->len++] = v->data[i];
    return r;
}

AXM_EXPORT void* axm_vec_append(void* a, void* b) {
    AxVec* va = (AxVec*)a;
    AxVec* vb = (AxVec*)b;
    AxVec* r = (AxVec*)axm_vec_new(va->len + vb->len);
    if (va->len > 0) memcpy(r->data, va->data, (size_t)va->len * sizeof(int64_t));
    if (vb->len > 0) memcpy(r->data + va->len, vb->data, (size_t)vb->len * sizeof(int64_t));
    r->len = va->len + vb->len;
    return r;
}

AXM_EXPORT void* axm_vec_concat(void* vecOfVecs) {
    AxVec* outer = (AxVec*)vecOfVecs;
    AxVec* r = (AxVec*)axm_vec_new(0);
    for (int64_t i = 0; i < outer->len; ++i) {
        AxVec* inner = (AxVec*)(uintptr_t)outer->data[i];
        if (!inner) continue;
        axm_vec_reserve(r, r->len + inner->len);
        if (inner->len > 0) memcpy(r->data + r->len, inner->data, (size_t)inner->len * sizeof(int64_t));
        r->len += inner->len;
    }
    return r;
}

AXM_EXPORT void axm_vec_reverse(void* p) {
    AxVec* v = (AxVec*)p;
    for (int64_t i = 0, j = v->len - 1; i < j; ++i, --j) {
        int64_t t = v->data[i];
        v->data[i] = v->data[j];
        v->data[j] = t;
    }
}

/* Closure layout: first word is the code pointer; remaining words are captures. */
static int64_t call0(void* clos) {
    typedef int64_t (*F)(void*);
    return ((F)(*(void**)clos))(clos);
}
static int64_t call1(void* clos, int64_t a) {
    typedef int64_t (*F)(void*, int64_t);
    return ((F)(*(void**)clos))(clos, a);
}
static int64_t call2(void* clos, int64_t a, int64_t b) {
    typedef int64_t (*F)(void*, int64_t, int64_t);
    return ((F)(*(void**)clos))(clos, a, b);
}
static int cmp_sign(int64_t ord) {
    if (ord <= 0) return -1;
    if (ord == 1) return 0;
    return 1;
}

static void merge_sort_rec(int64_t* a, int64_t* tmp, int64_t n, void* cmp) {
    if (n <= 1) return;
    int64_t mid = n / 2;
    merge_sort_rec(a, tmp, mid, cmp);
    merge_sort_rec(a + mid, tmp, n - mid, cmp);
    int64_t i = 0, j = mid, k = 0;
    while (i < mid && j < n) {
        /* stable: left wins on <= */
        if (cmp_sign(call2(cmp, a[i], a[j])) <= 0) tmp[k++] = a[i++];
        else tmp[k++] = a[j++];
    }
    while (i < mid) tmp[k++] = a[i++];
    while (j < n) tmp[k++] = a[j++];
    memcpy(a, tmp, (size_t)n * sizeof(int64_t));
}

AXM_EXPORT void axm_vec_sort(void* p, void* cmp) {
    AxVec* v = (AxVec*)p;
    if (v->len <= 1) return;
    int64_t* tmp = (int64_t*)axm_alloc(v->len * (int64_t)sizeof(int64_t));
    merge_sort_rec(v->data, tmp, v->len, cmp);
}

AXM_EXPORT void* axm_vec_sorted(void* p, void* cmp) {
    AxVec* v = (AxVec*)p;
    AxVec* r = (AxVec*)axm_vec_slice(v, 0, v->len);
    axm_vec_sort(r, cmp);
    return r;
}

typedef struct { int64_t key; int64_t val; } AxKV;
static void merge_sort_kv(AxKV* a, AxKV* tmp, int64_t n, void* cmp) {
    if (n <= 1) return;
    int64_t mid = n / 2;
    merge_sort_kv(a, tmp, mid, cmp);
    merge_sort_kv(a + mid, tmp, n - mid, cmp);
    int64_t i = 0, j = mid, k = 0;
    while (i < mid && j < n) {
        if (cmp_sign(call2(cmp, a[i].key, a[j].key)) <= 0) tmp[k++] = a[i++];
        else tmp[k++] = a[j++];
    }
    while (i < mid) tmp[k++] = a[i++];
    while (j < n) tmp[k++] = a[j++];
    memcpy(a, tmp, (size_t)n * sizeof(AxKV));
}

AXM_EXPORT void axm_vec_sort_by_key(void* p, void* keyfn, void* cmp) {
    AxVec* v = (AxVec*)p;
    if (v->len <= 1) return;
    AxKV* kv = (AxKV*)axm_alloc(v->len * (int64_t)sizeof(AxKV));
    for (int64_t i = 0; i < v->len; ++i) {
        kv[i].val = v->data[i];
        kv[i].key = call1(keyfn, v->data[i]); /* key evaluated once, left-to-right */
    }
    AxKV* tmp = (AxKV*)axm_alloc(v->len * (int64_t)sizeof(AxKV));
    merge_sort_kv(kv, tmp, v->len, cmp);
    for (int64_t i = 0; i < v->len; ++i) v->data[i] = kv[i].val;
}

AXM_EXPORT void* axm_vec_map(void* p, void* fn) {
    AxVec* v = (AxVec*)p;
    AxVec* r = (AxVec*)axm_vec_new(v->len);
    for (int64_t i = 0; i < v->len; ++i) r->data[i] = call1(fn, v->data[i]);
    r->len = v->len;
    return r;
}

AXM_EXPORT void* axm_vec_filter(void* p, void* pred) {
    AxVec* v = (AxVec*)p;
    AxVec* r = (AxVec*)axm_vec_new(0);
    for (int64_t i = 0; i < v->len; ++i) {
        if (call1(pred, v->data[i])) axm_vec_push(r, v->data[i]);
    }
    return r;
}

AXM_EXPORT int64_t axm_vec_count(void* p, void* pred) {
    AxVec* v = (AxVec*)p;
    int64_t n = 0;
    for (int64_t i = 0; i < v->len; ++i) if (call1(pred, v->data[i])) ++n;
    return n;
}

AXM_EXPORT void* axm_vec_find_opt(void* p, void* pred) {
    AxVec* v = (AxVec*)p;
    for (int64_t i = 0; i < v->len; ++i) {
        if (call1(pred, v->data[i])) return axm_opt_some(v->data[i]);
    }
    return NULL;
}

AXM_EXPORT int64_t axm_vec_fold(void* p, int64_t init, void* fn) {
    AxVec* v = (AxVec*)p;
    int64_t acc = init;
    for (int64_t i = 0; i < v->len; ++i) acc = call2(fn, acc, v->data[i]);
    return acc;
}

AXM_EXPORT int64_t axm_vec_fold_right(void* p, int64_t init, void* fn) {
    AxVec* v = (AxVec*)p;
    int64_t acc = init;
    for (int64_t i = v->len - 1; i >= 0; --i) acc = call2(fn, v->data[i], acc);
    return acc;
}

AXM_EXPORT void* axm_vec_flat(void* p, void* fn) {
    AxVec* v = (AxVec*)p;
    AxVec* r = (AxVec*)axm_vec_new(0);
    for (int64_t i = 0; i < v->len; ++i) {
        int64_t w = call1(fn, v->data[i]);
        AxVec* inner = (AxVec*)(uintptr_t)w;
        if (!inner) continue;
        axm_vec_reserve(r, r->len + inner->len);
        if (inner->len > 0) memcpy(r->data + r->len, inner->data, (size_t)inner->len * sizeof(int64_t));
        r->len += inner->len;
    }
    return r;
}

AXM_EXPORT void* axm_vec_accumulate(void* p, int64_t init, void* fn) {
    AxVec* v = (AxVec*)p;
    AxVec* r = (AxVec*)axm_vec_new(v->len + 1);
    r->data[0] = init;
    int64_t acc = init;
    for (int64_t i = 0; i < v->len; ++i) {
        acc = call2(fn, acc, v->data[i]);
        r->data[i + 1] = acc;
    }
    r->len = v->len + 1;
    return r;
}

AXM_EXPORT int64_t axm_vec_lower_bound(void* p, int64_t key, void* cmp) {
    AxVec* v = (AxVec*)p;
    int64_t lo = 0, hi = v->len;
    while (lo < hi) {
        int64_t mid = lo + (hi - lo) / 2;
        /* first index with cmp(v[mid], key) != Lt */
        if (call2(cmp, v->data[mid], key) == 0) lo = mid + 1;
        else hi = mid;
    }
    return lo;
}

AXM_EXPORT int64_t axm_vec_upper_bound(void* p, int64_t key, void* cmp) {
    AxVec* v = (AxVec*)p;
    int64_t lo = 0, hi = v->len;
    while (lo < hi) {
        int64_t mid = lo + (hi - lo) / 2;
        if (call2(cmp, v->data[mid], key) == 2) hi = mid;
        else lo = mid + 1;
    }
    return lo;
}

AXM_EXPORT int64_t axm_vec_binary_search(void* p, int64_t key, void* cmp) {
    AxVec* v = (AxVec*)p;
    int64_t i = axm_vec_lower_bound(p, key, cmp);
    if (i < v->len && call2(cmp, v->data[i], key) == 1) return 1;
    return 0;
}

AXM_EXPORT void* axm_vec_min_opt(void* p, void* cmp) {
    AxVec* v = (AxVec*)p;
    if (v->len == 0) return NULL;
    int64_t best = v->data[0];
    for (int64_t i = 1; i < v->len; ++i) {
        if (call2(cmp, v->data[i], best) == 0) best = v->data[i];
    }
    return axm_opt_some(best);
}

AXM_EXPORT void* axm_vec_max_opt(void* p, void* cmp) {
    AxVec* v = (AxVec*)p;
    if (v->len == 0) return NULL;
    int64_t best = v->data[0];
    for (int64_t i = 1; i < v->len; ++i) {
        if (call2(cmp, v->data[i], best) == 2) best = v->data[i];
    }
    return axm_opt_some(best);
}

AXM_EXPORT void* axm_vec_unique(void* p, void* cmp) {
    AxVec* v = (AxVec*)p;
    AxVec* r = (AxVec*)axm_vec_new(0);
    for (int64_t i = 0; i < v->len; ++i) {
        int found = 0;
        for (int64_t j = 0; j < r->len; ++j) {
            if (call2(cmp, r->data[j], v->data[i]) == 1) { found = 1; break; }
        }
        if (!found) axm_vec_push(r, v->data[i]);
    }
    return r;
}

AXM_EXPORT void* axm_vec_enumerate(void* p) {
    AxVec* v = (AxVec*)p;
    AxVec* r = (AxVec*)axm_vec_new(v->len);
    for (int64_t i = 0; i < v->len; ++i) {
        AxTuple* t = (AxTuple*)axm_tuple_new(2);
        t->data[0] = i;
        t->data[1] = v->data[i];
        r->data[i] = (int64_t)(uintptr_t)t;
    }
    r->len = v->len;
    return r;
}

AXM_EXPORT void* axm_vec_zip(void* pa, void* pb) {
    AxVec* a = (AxVec*)pa;
    AxVec* b = (AxVec*)pb;
    int64_t n = a->len < b->len ? a->len : b->len;
    AxVec* r = (AxVec*)axm_vec_new(n);
    for (int64_t i = 0; i < n; ++i) {
        AxTuple* t = (AxTuple*)axm_tuple_new(2);
        t->data[0] = a->data[i];
        t->data[1] = b->data[i];
        r->data[i] = (int64_t)(uintptr_t)t;
    }
    r->len = n;
    return r;
}

AXM_EXPORT void* axm_range(int64_t a, int64_t b, int64_t step) {
    if (step == 0) axm_trap("range: step must be non-zero");
    AxVec* r = (AxVec*)axm_vec_new(0);
    if (step > 0) {
        for (int64_t x = a; x < b; x += step) axm_vec_push(r, x);
    } else {
        for (int64_t x = a; x > b; x += step) axm_vec_push(r, x);
    }
    return r;
}

/* ------------------------------------------------------------------ */
/* Ordered Set / Map (sorted array + comparator closure)               */
/* ------------------------------------------------------------------ */

AXM_EXPORT void* axm_set_new(void* cmp) {
    AxSet* s = (AxSet*)axm_alloc(sizeof(AxSet));
    s->cmp = cmp;
    return s;
}

static int64_t set_lower(AxSet* s, int64_t v) {
    int64_t lo = 0, hi = s->len;
    while (lo < hi) {
        int64_t mid = lo + (hi - lo) / 2;
        if (call2(s->cmp, s->data[mid], v) == 0) lo = mid + 1;
        else hi = mid;
    }
    return lo;
}

static void set_reserve(AxSet* s, int64_t need) {
    if (need <= s->cap) return;
    int64_t cap = s->cap ? s->cap : 8;
    while (cap < need) cap *= 2;
    s->data = (int64_t*)axm_realloc(s->data, cap * (int64_t)sizeof(int64_t));
    s->cap = cap;
}

AXM_EXPORT void axm_set_insert(void* p, int64_t v) {
    AxSet* s = (AxSet*)p;
    int64_t i = set_lower(s, v);
    if (i < s->len && call2(s->cmp, s->data[i], v) == 1) return;
    set_reserve(s, s->len + 1);
    if (i < s->len) memmove(s->data + i + 1, s->data + i, (size_t)(s->len - i) * sizeof(int64_t));
    s->data[i] = v;
    s->len++;
}

AXM_EXPORT int64_t axm_set_contains(void* p, int64_t v) {
    AxSet* s = (AxSet*)p;
    int64_t i = set_lower(s, v);
    return (i < s->len && call2(s->cmp, s->data[i], v) == 1) ? 1 : 0;
}

AXM_EXPORT void axm_set_erase(void* p, int64_t v) {
    AxSet* s = (AxSet*)p;
    int64_t i = set_lower(s, v);
    if (i < s->len && call2(s->cmp, s->data[i], v) == 1) {
        if (i + 1 < s->len) memmove(s->data + i, s->data + i + 1, (size_t)(s->len - i - 1) * sizeof(int64_t));
        s->len--;
    }
}

AXM_EXPORT void axm_set_clear(void* p) { ((AxSet*)p)->len = 0; }
AXM_EXPORT int64_t axm_set_len(void* p) { return p ? ((AxSet*)p)->len : 0; }

AXM_EXPORT int64_t axm_set_at(void* p, int64_t i) {
    AxSet* s = (AxSet*)p;
    if (i < 0 || i >= s->len) axm_trap("at: set index out of bounds");
    return s->data[i];
}

AXM_EXPORT void* axm_map_new(void* cmp) {
    AxMap* m = (AxMap*)axm_alloc(sizeof(AxMap));
    m->cmp = cmp;
    return m;
}

static int64_t map_lower(AxMap* m, int64_t key) {
    int64_t lo = 0, hi = m->len;
    while (lo < hi) {
        int64_t mid = lo + (hi - lo) / 2;
        if (call2(m->cmp, m->data[mid].k, key) == 0) lo = mid + 1;
        else hi = mid;
    }
    return lo;
}

static void map_reserve(AxMap* m, int64_t need) {
    if (need <= m->cap) return;
    int64_t cap = m->cap ? m->cap : 8;
    while (cap < need) cap *= 2;
    m->data = (AxEntry*)axm_realloc(m->data, cap * (int64_t)sizeof(AxEntry));
    m->cap = cap;
}

AXM_EXPORT void axm_map_set(void* p, int64_t key, int64_t val) {
    AxMap* m = (AxMap*)p;
    int64_t i = map_lower(m, key);
    if (i < m->len && call2(m->cmp, m->data[i].k, key) == 1) {
        m->data[i].v = val;
        return;
    }
    map_reserve(m, m->len + 1);
    if (i < m->len) memmove(m->data + i + 1, m->data + i, (size_t)(m->len - i) * sizeof(AxEntry));
    m->data[i].k = key;
    m->data[i].v = val;
    m->len++;
}

AXM_EXPORT int64_t axm_map_contains(void* p, int64_t key) {
    AxMap* m = (AxMap*)p;
    int64_t i = map_lower(m, key);
    return (i < m->len && call2(m->cmp, m->data[i].k, key) == 1) ? 1 : 0;
}

AXM_EXPORT void* axm_map_get_opt(void* p, int64_t key) {
    AxMap* m = (AxMap*)p;
    int64_t i = map_lower(m, key);
    if (i < m->len && call2(m->cmp, m->data[i].k, key) == 1) return axm_opt_some(m->data[i].v);
    return NULL;
}

AXM_EXPORT int64_t axm_map_at(void* p, int64_t key) {
    AxMap* m = (AxMap*)p;
    int64_t i = map_lower(m, key);
    if (i < m->len && call2(m->cmp, m->data[i].k, key) == 1) return m->data[i].v;
    axm_trap("at: map key not found");
    return 0;
}

AXM_EXPORT void axm_map_erase(void* p, int64_t key) {
    AxMap* m = (AxMap*)p;
    int64_t i = map_lower(m, key);
    if (i < m->len && call2(m->cmp, m->data[i].k, key) == 1) {
        if (i + 1 < m->len) memmove(m->data + i, m->data + i + 1, (size_t)(m->len - i - 1) * sizeof(AxEntry));
        m->len--;
    }
}

AXM_EXPORT void axm_map_clear(void* p) { ((AxMap*)p)->len = 0; }
AXM_EXPORT int64_t axm_map_len(void* p) { return p ? ((AxMap*)p)->len : 0; }

AXM_EXPORT void* axm_map_keys(void* p) {
    AxMap* m = (AxMap*)p;
    AxVec* r = (AxVec*)axm_vec_new(m->len);
    for (int64_t i = 0; i < m->len; ++i) r->data[i] = m->data[i].k;
    r->len = m->len;
    return r;
}

AXM_EXPORT void* axm_map_values(void* p) {
    AxMap* m = (AxMap*)p;
    AxVec* r = (AxVec*)axm_vec_new(m->len);
    for (int64_t i = 0; i < m->len; ++i) r->data[i] = m->data[i].v;
    r->len = m->len;
    return r;
}

AXM_EXPORT int64_t axm_map_key_at(void* p, int64_t i) {
    AxMap* m = (AxMap*)p;
    if (i < 0 || i >= m->len) axm_trap("at: map index out of bounds");
    return m->data[i].k;
}

AXM_EXPORT int64_t axm_map_val_at(void* p, int64_t i) {
    AxMap* m = (AxMap*)p;
    if (i < 0 || i >= m->len) axm_trap("at: map index out of bounds");
    return m->data[i].v;
}

AXM_EXPORT void* axm_vec_group_by(void* p, void* keyfn, void* keycmp) {
    AxVec* v = (AxVec*)p;
    AxMap* m = (AxMap*)axm_map_new(keycmp);
    for (int64_t i = 0; i < v->len; ++i) {
        int64_t key = call1(keyfn, v->data[i]);
        int64_t idx = map_lower(m, key);
        if (idx < m->len && call2(m->cmp, m->data[idx].k, key) == 1) {
            AxVec* g = (AxVec*)(uintptr_t)m->data[idx].v;
            axm_vec_push(g, v->data[i]);
        } else {
            AxVec* g = (AxVec*)axm_vec_new(0);
            axm_vec_push(g, v->data[i]);
            /* insert sorted at idx */
            map_reserve(m, m->len + 1);
            if (idx < m->len) memmove(m->data + idx + 1, m->data + idx, (size_t)(m->len - idx) * sizeof(AxEntry));
            m->data[idx].k = key;
            m->data[idx].v = (int64_t)(uintptr_t)g;
            m->len++;
        }
    }
    return m;
}

/* ------------------------------------------------------------------ */
/* Closures                                                            */
/* ------------------------------------------------------------------ */

AXM_EXPORT void* axm_closure_new(int64_t ncaptures, void* code) {
    if (ncaptures < 0) axm_trap("negative closure size");
    int64_t* obj = (int64_t*)axm_alloc((1 + ncaptures) * (int64_t)sizeof(int64_t));
    obj[0] = (int64_t)(uintptr_t)code;
    return obj;
}

AXM_EXPORT void axm_closure_set(void* clos, int64_t index, int64_t word) {
    ((int64_t*)clos)[1 + index] = word;
}

AXM_EXPORT int64_t axm_closure_get(void* clos, int64_t index) {
    return ((int64_t*)clos)[1 + index];
}

AXM_EXPORT void* axm_closure_code(void* clos) {
    return (void*)(uintptr_t)((int64_t*)clos)[0];
}

/* ------------------------------------------------------------------ */
/* Ordering / comparison helpers                                       */
/* ------------------------------------------------------------------ */

AXM_EXPORT int32_t axm_cmp_i64(int64_t a, int64_t b) {
    return a < b ? 0 : (a > b ? 2 : 1);
}

AXM_EXPORT int32_t axm_cmp_bool(int64_t a, int64_t b) {
    return axm_cmp_i64(a ? 1 : 0, b ? 1 : 0);
}

AXM_EXPORT int32_t axm_cmp_char(int32_t a, int32_t b) {
    uint32_t ua = (uint32_t)a, ub = (uint32_t)b;
    return ua < ub ? 0 : (ua > ub ? 2 : 1);
}

AXM_EXPORT int32_t axm_cmp_f64_bits(int64_t aBits, int64_t bBits) {
    uint64_t ua = (uint64_t)aBits, ub = (uint64_t)bBits;
    uint64_t ka = (ua >> 63) ? ~ua : (ua ^ 0x8000000000000000ULL);
    uint64_t kb = (ub >> 63) ? ~ub : (ub ^ 0x8000000000000000ULL);
    return ka < kb ? 0 : (ka > kb ? 2 : 1);
}

AXM_EXPORT int32_t axm_cmp_str(const char* a, const char* b) {
    if (!a) a = "";
    if (!b) b = "";
    int c = strcmp(a, b);
    return c < 0 ? 0 : (c > 0 ? 2 : 1);
}

AXM_EXPORT int32_t axm_total_cmp(double a, double b) {
    int64_t ab, bb;
    memcpy(&ab, &a, sizeof(ab));
    memcpy(&bb, &b, sizeof(bb));
    return axm_cmp_f64_bits(ab, bb);
}

AXM_EXPORT int64_t axm_nan(double x) {
    return isnan(x) ? 1 : 0;
}

/* ------------------------------------------------------------------ */
/* Numeric prelude helpers                                             */
/* ------------------------------------------------------------------ */

AXM_EXPORT int64_t axm_pow_i64(int64_t base, int64_t exp) {
    if (exp < 0) axm_trap("pow: negative exponent");
    uint64_t result = 1;
    uint64_t b = (uint64_t)base;
    uint64_t e = (uint64_t)exp;
    while (e > 0) {
        if (e & 1) result *= b;
        b *= b;
        e >>= 1;
    }
    return (int64_t)result;
}

AXM_EXPORT double axm_pow_f64(double base, int64_t exp) {
    if (exp < 0) axm_trap("pow: negative exponent");
    double result = 1.0;
    double b = base;
    uint64_t e = (uint64_t)exp;
    while (e > 0) {
        if (e & 1) result *= b;
        b *= b;
        e >>= 1;
    }
    return result;
}

AXM_EXPORT int64_t axm_gcd_i64(int64_t a, int64_t b) {
    uint64_t ua = a < 0 ? (uint64_t)(-a) : (uint64_t)a;
    uint64_t ub = b < 0 ? (uint64_t)(-b) : (uint64_t)b;
    while (ub != 0) {
        uint64_t t = ua % ub;
        ua = ub;
        ub = t;
    }
    return (int64_t)ua;
}

AXM_EXPORT int64_t axm_lcm_i64(int64_t a, int64_t b) {
    if (a == 0 || b == 0) return 0;
    int64_t g = axm_gcd_i64(a, b);
    int64_t q = a / g;
    return q * b;
}

AXM_EXPORT double axm_floor_f64(double x) { return floor(x); }
AXM_EXPORT double axm_ceil_f64(double x) { return ceil(x); }
AXM_EXPORT double axm_trunc_f64(double x) { return trunc(x); }
AXM_EXPORT double axm_round_f64(double x) { return rint(x); }
AXM_EXPORT double axm_exp_f64(double x) { return exp(x); }
AXM_EXPORT double axm_log_f64(double x) { return log(x); }
AXM_EXPORT double axm_sin_f64(double x) { return sin(x); }
AXM_EXPORT double axm_cos_f64(double x) { return cos(x); }
AXM_EXPORT double axm_tan_f64(double x) { return tan(x); }
AXM_EXPORT double axm_sqrt_f64(double x) { return sqrt(x); }
AXM_EXPORT double axm_fabs_f64(double x) { return fabs(x); }

AXM_EXPORT int64_t axm_isqrt(int64_t n) {
    if (n < 0) axm_trap("isqrt: negative argument");
    if (n == 0) return 0;
    uint64_t x = (uint64_t)n;
    uint64_t r = (uint64_t)sqrt((double)x);
    while ((r + 1) <= x / (r + 1)) ++r;
    while (r > x / r) --r;
    return (int64_t)r;
}

static uint64_t axm_mul_mod(uint64_t a, uint64_t b, uint64_t m) {
    uint64_t res = 0;
    a %= m;
    while (b > 0) {
        if (b & 1) res = (res >= m - a) ? (res - (m - a)) : (res + a);
        b >>= 1;
        if (b > 0) a = (a >= m - a) ? (a - (m - a)) : (a + a);
    }
    return res;
}

AXM_EXPORT int64_t axm_powmod(int64_t a, int64_t e, int64_t m) {
    if (e < 0) axm_trap("powmod: negative exponent");
    if (m < 1) axm_trap("powmod: modulus must be >= 1");
    uint64_t mod = (uint64_t)m;
    uint64_t base = (uint64_t)(a % m);
    if (a < 0) base = (base + mod) % mod;
    uint64_t result = 1 % mod;
    uint64_t exp = (uint64_t)e;
    while (exp > 0) {
        if (exp & 1) result = axm_mul_mod(result, base, mod);
        base = axm_mul_mod(base, base, mod);
        exp >>= 1;
    }
    return (int64_t)result;
}

AXM_EXPORT void* axm_invmod_opt(int64_t a, int64_t m) {
    if (m < 1) axm_trap("invmod: modulus must be >= 1");
    int64_t old_r = a % m, r = m;
    if (old_r < 0) old_r += m;
    int64_t old_s = 1, s = 0;
    while (r != 0) {
        int64_t q = old_r / r;
        int64_t tr = old_r - q * r; old_r = r; r = tr;
        int64_t ts = old_s - q * s; old_s = s; s = ts;
    }
    if (old_r != 1) return NULL;
    int64_t inv = old_s % m;
    if (inv < 0) inv += m;
    return axm_opt_some(inv);
}

AXM_EXPORT int64_t axm_is_prime(int64_t n) {
    if (n < 2) return 0;
    if (n < 4) return 1;
    if ((n & 1) == 0) return 0;
    for (int64_t d = 3; d <= n / d; d += 2) {
        if (n % d == 0) return 0;
    }
    return 1;
}

AXM_EXPORT void* axm_factorize(int64_t n, void* cmp) {
    if (n < 1) axm_trap("factorize: argument must be >= 1");
    AxMap* m = (AxMap*)axm_map_new(cmp);
    int64_t x = n;
    for (int64_t p = 2; p <= x / p; ++p) {
        if (x % p == 0) {
            int64_t cnt = 0;
            while (x % p == 0) { x /= p; ++cnt; }
            axm_map_set(m, p, cnt);
        }
    }
    if (x > 1) axm_map_set(m, x, 1);
    return m;
}

AXM_EXPORT void* axm_sieve(int64_t n) {
    AxVec* v = (AxVec*)axm_vec_new(0);
    if (n < 2) return v;
    char* composite = (char*)axm_alloc(n + 1);
    for (int64_t i = 2; i <= n; ++i) {
        if (!composite[i]) {
            axm_vec_push(v, i);
            if (i <= n / i) {
                for (int64_t j = i * i; j <= n; j += i) composite[j] = 1;
            }
        }
    }
    return v;
}

AXM_EXPORT int64_t axm_ncr(int64_t n, int64_t k) {
    if (n < 0) axm_trap("ncr: negative n");
    if (k < 0 || k > n) return 0;
    if (k > n - k) k = n - k;
    uint64_t result = 1;
    for (int64_t i = 1; i <= k; ++i) {
        uint64_t x = (uint64_t)(n - k + i);
        uint64_t d = (uint64_t)i;
        uint64_t g = (uint64_t)axm_gcd_i64((int64_t)x, (int64_t)d);
        x /= g; d /= g;
        g = (uint64_t)axm_gcd_i64((int64_t)result, (int64_t)d);
        result /= g; d /= g;
        if (d != 1) result /= d;
        result *= x;
    }
    return (int64_t)result;
}

AXM_EXPORT int64_t axm_npr(int64_t n, int64_t k) {
    if (n < 0) axm_trap("npr: negative n");
    if (k < 0 || k > n) return 0;
    uint64_t result = 1;
    for (int64_t i = 0; i < k; ++i) result *= (uint64_t)(n - i);
    return (int64_t)result;
}

AXM_EXPORT int64_t axm_catalan(int64_t n) {
    if (n < 0) axm_trap("catalan: negative n");
    if (n == 0) return 1;
    return axm_ncr(2 * n, n) / (n + 1);
}

AXM_EXPORT int64_t axm_fib(int64_t n) {
    if (n < 0) axm_trap("fib: negative n");
    int64_t a = 0, b = 1;
    for (int64_t i = 0; i < n; ++i) {
        int64_t t = a + b;
        a = b;
        b = t;
    }
    return a;
}

/* ------------------------------------------------------------------ */
/* Random number generator: SplitMix64 seeding + xoshiro256**           */
/* ------------------------------------------------------------------ */

typedef struct { uint64_t s[4]; } AxRng;

static uint64_t splitmix64(uint64_t* x) {
    uint64_t z = (*x += 0x9e3779b97f4a7c15ULL);
    z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9ULL;
    z = (z ^ (z >> 27)) * 0x94d049bb133111ebULL;
    return z ^ (z >> 31);
}

static uint64_t rotl64(uint64_t x, int k) {
    return (x << k) | (x >> (64 - k));
}

static uint64_t xoshiro_next(AxRng* r) {
    uint64_t* s = r->s;
    uint64_t result = rotl64(s[1] * 5, 7) * 9;
    uint64_t t = s[1] << 17;
    s[2] ^= s[0];
    s[3] ^= s[1];
    s[1] ^= s[2];
    s[0] ^= s[3];
    s[2] ^= t;
    s[3] = rotl64(s[3], 45);
    return result;
}

AXM_EXPORT void* axm_rng_new(int64_t seed) {
    AxRng* r = (AxRng*)axm_alloc(sizeof(AxRng));
    uint64_t x = (uint64_t)seed;
    r->s[0] = splitmix64(&x);
    r->s[1] = splitmix64(&x);
    r->s[2] = splitmix64(&x);
    r->s[3] = splitmix64(&x);
    return r;
}

AXM_EXPORT int64_t axm_rng_next_int(void* p) {
    return (int64_t)xoshiro_next((AxRng*)p);
}

AXM_EXPORT double axm_rng_next_f64(void* p) {
    uint64_t u = xoshiro_next((AxRng*)p);
    return (double)(u >> 11) * (1.0 / 9007199254740992.0);
}

AXM_EXPORT void axm_rng_shuffle(void* p, void* vec) {
    AxVec* v = (AxVec*)vec;
    for (int64_t i = v->len - 1; i >= 1; --i) {
        uint64_t j = xoshiro_next((AxRng*)p) % (uint64_t)(i + 1);
        int64_t t = v->data[i];
        v->data[i] = v->data[j];
        v->data[j] = t;
    }
}

/* ------------------------------------------------------------------ */
/* Composite formatting helpers (formatter callbacks append to sb)      */
/* ------------------------------------------------------------------ */

typedef void (*AxFmt)(void* sb, int64_t word);

AXM_EXPORT void axm_fmt_vec(void* sb, void* vec, void* fn) {
    AxVec* v = (AxVec*)vec;
    AxFmt f = (AxFmt)fn;
    axm_sb_add_str(sb, "[");
    for (int64_t i = 0; i < v->len; ++i) {
        if (i > 0) axm_sb_add_str(sb, " ");
        f(sb, v->data[i]);
    }
    axm_sb_add_str(sb, "]");
}

AXM_EXPORT void axm_fmt_list(void* sb, void* list, void* fn) {
    AxCons* c = (AxCons*)list;
    AxFmt f = (AxFmt)fn;
    axm_sb_add_str(sb, "(list");
    while (c) {
        axm_sb_add_str(sb, " ");
        f(sb, c->head);
        c = c->tail;
    }
    axm_sb_add_str(sb, ")");
}

AXM_EXPORT void axm_fmt_set(void* sb, void* set, void* fn) {
    AxSet* s = (AxSet*)set;
    AxFmt f = (AxFmt)fn;
    axm_sb_add_str(sb, "#{");
    for (int64_t i = 0; i < s->len; ++i) {
        if (i > 0) axm_sb_add_str(sb, " ");
        f(sb, s->data[i]);
    }
    axm_sb_add_str(sb, "}");
}

AXM_EXPORT void axm_fmt_map(void* sb, void* map, void* keyfn, void* valfn) {
    AxMap* m = (AxMap*)map;
    AxFmt kf = (AxFmt)keyfn;
    AxFmt vf = (AxFmt)valfn;
    axm_sb_add_str(sb, "{");
    for (int64_t i = 0; i < m->len; ++i) {
        if (i > 0) axm_sb_add_str(sb, " ");
        kf(sb, m->data[i].k);
        axm_sb_add_str(sb, " ");
        vf(sb, m->data[i].v);
    }
    axm_sb_add_str(sb, "}");
}

/* ------------------------------------------------------------------ */
/* Additional comparison / equality / reference helpers                 */
/* ------------------------------------------------------------------ */

AXM_EXPORT int32_t axm_cmp_f32_bits(int64_t aBits, int64_t bBits) {
    uint32_t ua = (uint32_t)aBits, ub = (uint32_t)bBits;
    uint32_t ka = (ua >> 31) ? ~ua : (ua ^ 0x80000000u);
    uint32_t kb = (ub >> 31) ? ~ub : (ub ^ 0x80000000u);
    return ka < kb ? 0 : (ka > kb ? 2 : 1);
}

AXM_EXPORT int64_t axm_str_eq(const char* a, const char* b) {
    if (!a) a = "";
    if (!b) b = "";
    return strcmp(a, b) == 0 ? 1 : 0;
}

AXM_EXPORT void* axm_vec_index_of_opt(void* p, int64_t word, void* eq) {
    AxVec* v = (AxVec*)p;
    for (int64_t i = 0; i < v->len; ++i) {
        if (call2(eq, v->data[i], word)) return axm_opt_some(i);
    }
    return NULL;
}

AXM_EXPORT int64_t axm_vec_contains(void* p, int64_t word, void* eq) {
    AxVec* v = (AxVec*)p;
    for (int64_t i = 0; i < v->len; ++i) {
        if (call2(eq, v->data[i], word)) return 1;
    }
    return 0;
}

AXM_EXPORT int64_t axm_vec_eq(void* pa, void* pb, void* eq) {
    AxVec* a = (AxVec*)pa;
    AxVec* b = (AxVec*)pb;
    if (a == b) return 1;
    if (a->len != b->len) return 0;
    for (int64_t i = 0; i < a->len; ++i) {
        if (!call2(eq, a->data[i], b->data[i])) return 0;
    }
    return 1;
}

AXM_EXPORT int32_t axm_cmp_vec(void* pa, void* pb, void* cmp) {
    AxVec* a = (AxVec*)pa;
    AxVec* b = (AxVec*)pb;
    int64_t n = a->len < b->len ? a->len : b->len;
    for (int64_t i = 0; i < n; ++i) {
        int64_t c = call2(cmp, a->data[i], b->data[i]);
        if (c != 1) return (int32_t)c;
    }
    return a->len < b->len ? 0 : (a->len > b->len ? 2 : 1);
}

AXM_EXPORT int64_t axm_list_eq(void* pa, void* pb, void* eq) {
    AxCons* a = (AxCons*)pa;
    AxCons* b = (AxCons*)pb;
    if (a == b) return 1;
    while (a && b) {
        if (!call2(eq, a->head, b->head)) return 0;
        a = a->tail;
        b = b->tail;
    }
    return (!a && !b) ? 1 : 0;
}

AXM_EXPORT int32_t axm_cmp_list(void* pa, void* pb, void* cmp) {
    AxCons* a = (AxCons*)pa;
    AxCons* b = (AxCons*)pb;
    while (a && b) {
        int64_t c = call2(cmp, a->head, b->head);
        if (c != 1) return (int32_t)c;
        a = a->tail;
        b = b->tail;
    }
    if (!a && !b) return 1;
    return !a ? 0 : 2;
}

AXM_EXPORT int64_t axm_set_eq(void* pa, void* pb, void* eq) {
    AxSet* a = (AxSet*)pa;
    AxSet* b = (AxSet*)pb;
    if (a == b) return 1;
    if (a->len != b->len) return 0;
    for (int64_t i = 0; i < a->len; ++i) {
        if (!call2(eq, a->data[i], b->data[i])) return 0;
    }
    return 1;
}

AXM_EXPORT int32_t axm_cmp_set(void* pa, void* pb, void* cmp) {
    AxSet* a = (AxSet*)pa;
    AxSet* b = (AxSet*)pb;
    int64_t n = a->len < b->len ? a->len : b->len;
    for (int64_t i = 0; i < n; ++i) {
        int64_t c = call2(cmp, a->data[i], b->data[i]);
        if (c != 1) return (int32_t)c;
    }
    return a->len < b->len ? 0 : (a->len > b->len ? 2 : 1);
}

AXM_EXPORT int64_t axm_map_eq(void* pa, void* pb, void* keyeq, void* valeq) {
    AxMap* a = (AxMap*)pa;
    AxMap* b = (AxMap*)pb;
    if (a == b) return 1;
    if (a->len != b->len) return 0;
    for (int64_t i = 0; i < a->len; ++i) {
        if (!call2(keyeq, a->data[i].k, b->data[i].k)) return 0;
        if (!call2(valeq, a->data[i].v, b->data[i].v)) return 0;
    }
    return 1;
}

AXM_EXPORT int32_t axm_cmp_map(void* pa, void* pb, void* keycmp, void* valcmp) {
    AxMap* a = (AxMap*)pa;
    AxMap* b = (AxMap*)pb;
    int64_t n = a->len < b->len ? a->len : b->len;
    for (int64_t i = 0; i < n; ++i) {
        int64_t c = call2(keycmp, a->data[i].k, b->data[i].k);
        if (c != 1) return (int32_t)c;
        c = call2(valcmp, a->data[i].v, b->data[i].v);
        if (c != 1) return (int32_t)c;
    }
    return a->len < b->len ? 0 : (a->len > b->len ? 2 : 1);
}

typedef struct { int64_t val; } AxRef;

AXM_EXPORT void* axm_ref_new(int64_t word) {
    AxRef* r = (AxRef*)axm_alloc(sizeof(AxRef));
    r->val = word;
    return r;
}

AXM_EXPORT int64_t axm_ref_get(void* p) {
    if (!p) axm_trap("invalid Ref");
    return ((AxRef*)p)->val;
}

AXM_EXPORT void axm_ref_set(void* p, int64_t word) {
    if (!p) axm_trap("invalid Ref");
    ((AxRef*)p)->val = word;
}

AXM_EXPORT void axm_free(void* p) {
    /* Reserved for future use; AXIOM containers live for the process lifetime. */
    (void)p;
}

AXM_EXPORT void axm_fmt_opt(void* sb, void* opt, void* fn) {
    if (!opt) {
        axm_sb_add_str(sb, "None");
        return;
    }
    AxFmt f = (AxFmt)fn;
    axm_sb_add_str(sb, "(Some ");
    f(sb, *(int64_t*)opt);
    axm_sb_add_str(sb, ")");
}

AXM_EXPORT void axm_fmt_res(void* sb, void* res, void* okfn, void* errfn) {
    if (!res) axm_trap("invalid Res value");
    AxRes* r = (AxRes*)res;
    AxFmt f = (AxFmt)(r->tag == 0 ? okfn : errfn);
    axm_sb_add_str(sb, r->tag == 0 ? "(Ok " : "(Err ");
    f(sb, r->val);
    axm_sb_add_str(sb, ")");
}

AXM_EXPORT int64_t axm_eq_opt(void* a, void* b, void* eq) {
    if (a == b) return 1;
    if (!a || !b) return 0;
    return call2(eq, *(int64_t*)a, *(int64_t*)b);
}

AXM_EXPORT int64_t axm_eq_res(void* a, void* b, void* okeq, void* erreq) {
    if (a == b) return 1;
    if (!a || !b) return 0;
    AxRes* ra = (AxRes*)a;
    AxRes* rb = (AxRes*)b;
    if (ra->tag != rb->tag) return 0;
    return call2(ra->tag == 0 ? okeq : erreq, ra->val, rb->val);
}

AXM_EXPORT int32_t axm_cmp_opt(void* a, void* b, void* cmp) {
    if (a == b) return 1;
    if (!a) return 0;
    if (!b) return 2;
    return (int32_t)call2(cmp, *(int64_t*)a, *(int64_t*)b);
}

AXM_EXPORT int32_t axm_cmp_res(void* a, void* b, void* okcmp, void* errcmp) {
    if (a == b) return 1;
    if (!a) return 0;
    if (!b) return 2;
    AxRes* ra = (AxRes*)a;
    AxRes* rb = (AxRes*)b;
    if (ra->tag != rb->tag) return ra->tag < rb->tag ? 0 : 2;
    return (int32_t)call2(ra->tag == 0 ? okcmp : errcmp, ra->val, rb->val);
}

AXM_EXPORT void axm_assert(int64_t cond, const char* msg) {
    if (!cond) axm_trap(msg ? msg : "assertion failed");
}

AXM_EXPORT void axm_assert_close(double a, double b, double eps) {
    if (isnan(eps) || isinf(eps) || eps < 0.0 || isnan(a) || isnan(b)) axm_trap("assert_close!: invalid arguments");
    double d = a - b;
    if (d < 0) d = -d;
    if (!(d <= eps)) axm_trap("assert_close!: |a-b| > eps");
}

AXM_EXPORT void* axm_str_chars(const char* s) {
    if (!s) s = "";
    int64_t len = (int64_t)strlen(s);
    AxVec* v = (AxVec*)axm_vec_new(0);
    int64_t pos = 0;
    while (pos < len) {
        int32_t cp;
        utf8_decode(s, len, &pos, &cp);
        axm_vec_push(v, (int64_t)(uint32_t)cp);
    }
    return v;
}

/* ------------------------------------------------------------------ */
/* Matrix helpers (Vec of Vec of words)                                 */
/* ------------------------------------------------------------------ */

AXM_EXPORT void* axm_mat_new(int64_t n, int64_t m, int64_t word) {
    if (n < 0 || m < 0) axm_trap("mat: negative dimension");
    AxVec* outer = (AxVec*)axm_vec_new(n);
    for (int64_t i = 0; i < n; ++i) {
        AxVec* row = (AxVec*)axm_vec_fill(m, word);
        axm_vec_push(outer, (int64_t)(uintptr_t)row);
    }
    return outer;
}

AXM_EXPORT void* axm_mat_transpose(void* pm) {
    AxVec* m = (AxVec*)pm;
    int64_t n = m->len;
    int64_t cols = -1;
    for (int64_t i = 0; i < n; ++i) {
        AxVec* row = (AxVec*)(uintptr_t)m->data[i];
        if (!row) axm_trap("transpose: null row");
        if (cols < 0) cols = row->len;
        else if (row->len != cols) axm_trap("transpose: rows must have equal length");
    }
    if (cols < 0) cols = 0;
    AxVec* r = (AxVec*)axm_vec_new(cols);
    for (int64_t c = 0; c < cols; ++c) {
        AxVec* row = (AxVec*)axm_vec_new(n);
        for (int64_t i = 0; i < n; ++i) {
            AxVec* src = (AxVec*)(uintptr_t)m->data[i];
            axm_vec_push(row, src->data[c]);
        }
        axm_vec_push(r, (int64_t)(uintptr_t)row);
    }
    return r;
}

AXM_EXPORT void* axm_mat_identity(int64_t n, int64_t zeroWord, int64_t oneWord) {
    if (n < 0) axm_trap("identity: negative dimension");
    AxVec* outer = (AxVec*)axm_vec_new(n);
    for (int64_t i = 0; i < n; ++i) {
        AxVec* row = (AxVec*)axm_vec_fill(n, zeroWord);
        row->data[i] = oneWord;
        axm_vec_push(outer, (int64_t)(uintptr_t)row);
    }
    return outer;
}

static void mat_dims(void* pm, int64_t* rows, int64_t* cols) {
    AxVec* m = (AxVec*)pm;
    *rows = m->len;
    if (m->len == 0) { *cols = 0; return; }
    AxVec* first = (AxVec*)(uintptr_t)m->data[0];
    if (!first) axm_trap("matrix has null row");
    *cols = first->len;
    for (int64_t i = 1; i < m->len; ++i) {
        AxVec* row = (AxVec*)(uintptr_t)m->data[i];
        if (!row || row->len != *cols) axm_trap("matrix rows must have equal length");
    }
}

AXM_EXPORT void* axm_matmul_i64(void* pa, void* pb) {
    int64_t an, am, bn, bm;
    mat_dims(pa, &an, &am);
    mat_dims(pb, &bn, &bm);
    if (am != bn) axm_trap("matmul: inner dimensions do not match");
    AxVec* a = (AxVec*)pa;
    AxVec* b = (AxVec*)pb;
    AxVec* r = (AxVec*)axm_mat_new(an, bm, 0);
    for (int64_t i = 0; i < an; ++i) {
        AxVec* ai = (AxVec*)(uintptr_t)a->data[i];
        AxVec* ri = (AxVec*)(uintptr_t)r->data[i];
        for (int64_t j = 0; j < bm; ++j) {
            uint64_t sum = 0;
            for (int64_t k = 0; k < am; ++k) {
                AxVec* bk = (AxVec*)(uintptr_t)b->data[k];
                sum += (uint64_t)ai->data[k] * (uint64_t)bk->data[j];
            }
            ri->data[j] = (int64_t)sum;
        }
    }
    return r;
}

AXM_EXPORT void* axm_matmul_f64(void* pa, void* pb) {
    int64_t an, am, bn, bm;
    mat_dims(pa, &an, &am);
    mat_dims(pb, &bn, &bm);
    if (am != bn) axm_trap("matmul: inner dimensions do not match");
    AxVec* a = (AxVec*)pa;
    AxVec* b = (AxVec*)pb;
    AxVec* r = (AxVec*)axm_mat_new(an, bm, 0);
    for (int64_t i = 0; i < an; ++i) {
        AxVec* ai = (AxVec*)(uintptr_t)a->data[i];
        AxVec* ri = (AxVec*)(uintptr_t)r->data[i];
        for (int64_t j = 0; j < bm; ++j) {
            double sum = 0.0;
            for (int64_t k = 0; k < am; ++k) {
                AxVec* bk = (AxVec*)(uintptr_t)b->data[k];
                double x, y;
                memcpy(&x, &ai->data[k], sizeof(x));
                memcpy(&y, &bk->data[j], sizeof(y));
                sum += x * y;
            }
            ri->data[j] = 0;
            memcpy(&ri->data[j], &sum, sizeof(sum));
        }
    }
    return r;
}

static void* matpow_common(void* pa, int64_t e, int isF64, int64_t zeroWord, int64_t oneWord) {
    if (e < 0) axm_trap("matpow: negative exponent");
    int64_t n, m;
    mat_dims(pa, &n, &m);
    if (n != m) axm_trap("matpow: matrix must be square");
    void* result = axm_mat_identity(n, zeroWord, oneWord);
    void* base = pa;
    int64_t exp = e;
    while (exp > 0) {
        if (exp & 1) result = isF64 ? axm_matmul_f64(result, base) : axm_matmul_i64(result, base);
        exp >>= 1;
        if (exp > 0) base = isF64 ? axm_matmul_f64(base, base) : axm_matmul_i64(base, base);
    }
    return result;
}

AXM_EXPORT void* axm_matpow_i64(void* pa, int64_t e) {
    return matpow_common(pa, e, 0, 0, 1);
}

AXM_EXPORT void* axm_matpow_f64(void* pa, int64_t e) {
    int64_t zeroBits = 0, oneBits = 0;
    double one = 1.0;
    memcpy(&oneBits, &one, sizeof(oneBits));
    return matpow_common(pa, e, 1, zeroBits, oneBits);
}

AXM_EXPORT int64_t axm_opt_get_or(void* box, int64_t def) {
    return box ? *(int64_t*)box : def;
}

AXM_EXPORT int64_t axm_res_val_or(void* p, int64_t def) {
    return p ? ((AxRes*)p)->val : def;
}

AXM_EXPORT int64_t axm_list_head_or(void* p, int64_t def) {
    return p ? ((AxCons*)p)->head : def;
}

AXM_EXPORT void* axm_list_tail_or(void* p, void* def) {
    return p ? (void*)((AxCons*)p)->tail : def;
}

/* ------------------------------------------------------------------ */
/* algo module: Dsu, Heap, Deque, SegTree, Fenwick, Graph               */
/* ------------------------------------------------------------------ */

typedef struct { int64_t n; int64_t* parent; int64_t* size; } AxDsu;

AXM_EXPORT void* axm_dsu_new(int64_t n) {
    if (n < 0) axm_trap("dsu: negative size");
    AxDsu* d = (AxDsu*)axm_alloc(sizeof(AxDsu));
    d->n = n;
    d->parent = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    d->size = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    for (int64_t i = 0; i < n; ++i) { d->parent[i] = i; d->size[i] = 1; }
    return d;
}

static int64_t dsu_find_root(AxDsu* d, int64_t x) {
    if (!d || x < 0 || x >= d->n) axm_trap("dsu: index out of range");
    int64_t r = x;
    while (d->parent[r] != r) r = d->parent[r];
    while (d->parent[x] != x) {
        int64_t nxt = d->parent[x];
        d->parent[x] = r;
        x = nxt;
    }
    return r;
}

AXM_EXPORT int64_t axm_dsu_find(void* p, int64_t x) {
    return dsu_find_root((AxDsu*)p, x);
}

AXM_EXPORT int64_t axm_dsu_union(void* p, int64_t a, int64_t b) {
    AxDsu* d = (AxDsu*)p;
    int64_t ra = dsu_find_root(d, a);
    int64_t rb = dsu_find_root(d, b);
    if (ra == rb) return 0;
    if (d->size[ra] < d->size[rb]) { int64_t tmp = ra; ra = rb; rb = tmp; }
    d->parent[rb] = ra;
    d->size[ra] += d->size[rb];
    return 1;
}

typedef struct { int64_t len, cap; int64_t* data; void* cmp; } AxHeap;

AXM_EXPORT void* axm_heap_new(void* cmp) {
    AxHeap* h = (AxHeap*)axm_alloc(sizeof(AxHeap));
    h->cmp = cmp;
    return h;
}

static void heap_reserve(AxHeap* h, int64_t need) {
    if (need <= h->cap) return;
    int64_t cap = h->cap ? h->cap : 8;
    while (cap < need) cap *= 2;
    h->data = (int64_t*)axm_realloc(h->data, cap * (int64_t)sizeof(int64_t));
    h->cap = cap;
}

AXM_EXPORT void axm_heap_push(void* p, int64_t v) {
    AxHeap* h = (AxHeap*)p;
    heap_reserve(h, h->len + 1);
    int64_t i = h->len++;
    h->data[i] = v;
    while (i > 0) {
        int64_t par = (i - 1) / 2;
        if (call2(h->cmp, h->data[i], h->data[par]) != 0) break; /* not Lt */
        int64_t t = h->data[i]; h->data[i] = h->data[par]; h->data[par] = t;
        i = par;
    }
}

AXM_EXPORT int64_t axm_heap_pop(void* p) {
    AxHeap* h = (AxHeap*)p;
    if (h->len == 0) axm_trap("heap_pop!: empty heap");
    int64_t top = h->data[0];
    h->len--;
    if (h->len > 0) {
        h->data[0] = h->data[h->len];
        int64_t i = 0;
        for (;;) {
            int64_t l = 2 * i + 1, r = 2 * i + 2, best = i;
            if (l < h->len && call2(h->cmp, h->data[l], h->data[best]) == 0) best = l;
            if (r < h->len && call2(h->cmp, h->data[r], h->data[best]) == 0) best = r;
            if (best == i) break;
            int64_t t = h->data[i]; h->data[i] = h->data[best]; h->data[best] = t;
            i = best;
        }
    }
    return top;
}

AXM_EXPORT int64_t axm_heap_peek(void* p) {
    AxHeap* h = (AxHeap*)p;
    if (h->len == 0) axm_trap("heap_peek: empty heap");
    return h->data[0];
}

AXM_EXPORT int64_t axm_heap_len(void* p) { return p ? ((AxHeap*)p)->len : 0; }
AXM_EXPORT void axm_heap_clear(void* p) { ((AxHeap*)p)->len = 0; }

typedef struct { int64_t len, cap, head; int64_t* data; } AxDeque;

AXM_EXPORT void* axm_deque_new(void) {
    return axm_alloc(sizeof(AxDeque));
}

static void deque_reserve(AxDeque* d, int64_t need) {
    if (need <= d->cap) return;
    int64_t cap = d->cap ? d->cap : 8;
    while (cap < need) cap *= 2;
    int64_t* nd = (int64_t*)axm_alloc(cap * (int64_t)sizeof(int64_t));
    for (int64_t i = 0; i < d->len; ++i) nd[i] = d->data[(d->head + i) % d->cap];
    d->data = nd;
    d->cap = cap;
    d->head = 0;
}

AXM_EXPORT void axm_deque_push_front(void* p, int64_t v) {
    AxDeque* d = (AxDeque*)p;
    deque_reserve(d, d->len + 1);
    d->head = (d->head - 1 + d->cap) % d->cap;
    d->data[d->head] = v;
    d->len++;
}

AXM_EXPORT void axm_deque_push_back(void* p, int64_t v) {
    AxDeque* d = (AxDeque*)p;
    deque_reserve(d, d->len + 1);
    d->data[(d->head + d->len) % d->cap] = v;
    d->len++;
}

AXM_EXPORT void* axm_deque_pop_front(void* p) {
    AxDeque* d = (AxDeque*)p;
    if (d->len == 0) return NULL;
    int64_t v = d->data[d->head];
    d->head = (d->head + 1) % d->cap;
    d->len--;
    return axm_opt_some(v);
}

AXM_EXPORT void* axm_deque_pop_back(void* p) {
    AxDeque* d = (AxDeque*)p;
    if (d->len == 0) return NULL;
    int64_t idx = (d->head + d->len - 1) % d->cap;
    int64_t v = d->data[idx];
    d->len--;
    return axm_opt_some(v);
}

AXM_EXPORT int64_t axm_deque_len(void* p) { return p ? ((AxDeque*)p)->len : 0; }
AXM_EXPORT void axm_deque_clear(void* p) { AxDeque* d = (AxDeque*)p; d->len = 0; d->head = 0; }

typedef struct { int64_t n, size; int64_t* tree; void* op; int64_t identity; } AxSegTree;

AXM_EXPORT void* axm_segtree_new(int64_t n, void* op, int64_t identity) {
    if (n < 0) axm_trap("segtree: negative size");
    AxSegTree* st = (AxSegTree*)axm_alloc(sizeof(AxSegTree));
    st->n = n; st->op = op; st->identity = identity;
    int64_t size = 1;
    while (size < n) size <<= 1;
    st->size = size;
    st->tree = (int64_t*)axm_alloc((2 * size) * (int64_t)sizeof(int64_t));
    for (int64_t i = 0; i < 2 * size; ++i) st->tree[i] = identity;
    return st;
}

AXM_EXPORT void axm_segtree_set(void* p, int64_t i, int64_t v) {
    AxSegTree* st = (AxSegTree*)p;
    if (i < 0 || i >= st->n) axm_trap("segtree_set!: index out of range");
    int64_t idx = st->size + i;
    st->tree[idx] = v;
    while (idx > 1) {
        idx >>= 1;
        st->tree[idx] = call2(st->op, st->tree[2 * idx], st->tree[2 * idx + 1]);
    }
}

AXM_EXPORT int64_t axm_segtree_fold(void* p, int64_t l, int64_t r) {
    AxSegTree* st = (AxSegTree*)p;
    if (l < 0 || l > r || r > st->n) axm_trap("segtree_fold: invalid range");
    int64_t left = st->identity, right = st->identity;
    int64_t a = l + st->size, b = r + st->size;
    while (a < b) {
        if (a & 1) left = call2(st->op, left, st->tree[a++]);
        if (b & 1) right = call2(st->op, st->tree[--b], right);
        a >>= 1; b >>= 1;
    }
    return call2(st->op, left, right);
}

typedef struct { int64_t n; int64_t* tree; } AxFenwick;

AXM_EXPORT void* axm_fenwick_new(int64_t n) {
    if (n < 0) axm_trap("fenwick: negative size");
    AxFenwick* f = (AxFenwick*)axm_alloc(sizeof(AxFenwick));
    f->n = n;
    f->tree = (int64_t*)axm_alloc((n + 1) * (int64_t)sizeof(int64_t));
    return f;
}

AXM_EXPORT void axm_bit_add_i64(void* p, int64_t i, int64_t delta) {
    AxFenwick* f = (AxFenwick*)p;
    if (i < 0 || i >= f->n) axm_trap("bit_add!: index out of range");
    for (int64_t j = i + 1; j <= f->n; j += (j & -j)) f->tree[j] += delta;
}

AXM_EXPORT int64_t axm_bit_sum_i64(void* p, int64_t i) {
    AxFenwick* f = (AxFenwick*)p;
    if (i < 0 || i > f->n) axm_trap("bit_sum: index out of range");
    int64_t s = 0;
    for (int64_t j = i; j > 0; j -= (j & -j)) s += f->tree[j];
    return s;
}

AXM_EXPORT void axm_bit_add_f64(void* p, int64_t i, int64_t deltaBits) {
    AxFenwick* f = (AxFenwick*)p;
    if (i < 0 || i >= f->n) axm_trap("bit_add!: index out of range");
    double delta;
    memcpy(&delta, &deltaBits, sizeof(delta));
    for (int64_t j = i + 1; j <= f->n; j += (j & -j)) {
        double cur;
        memcpy(&cur, &f->tree[j], sizeof(cur));
        cur += delta;
        memcpy(&f->tree[j], &cur, sizeof(cur));
    }
}

AXM_EXPORT int64_t axm_bit_sum_f64(void* p, int64_t i) {
    AxFenwick* f = (AxFenwick*)p;
    if (i < 0 || i > f->n) axm_trap("bit_sum: index out of range");
    double s = 0.0;
    for (int64_t j = i; j > 0; j -= (j & -j)) {
        double cur;
        memcpy(&cur, &f->tree[j], sizeof(cur));
        s += cur;
    }
    int64_t bits;
    memcpy(&bits, &s, sizeof(bits));
    return bits;
}

/* Graph: adjacency matrix of Int weights; INT64_MIN = no edge */
#define AXM_NO_EDGE INT64_MIN
typedef struct { int64_t n; int64_t* w; } AxGraph;

AXM_EXPORT void* axm_graph_new(int64_t n) {
    if (n < 0) axm_trap("graph: negative vertex count");
    AxGraph* g = (AxGraph*)axm_alloc(sizeof(AxGraph));
    g->n = n;
    g->w = (int64_t*)axm_alloc((n > 0 ? n * n : 1) * (int64_t)sizeof(int64_t));
    for (int64_t i = 0; i < n * n; ++i) g->w[i] = AXM_NO_EDGE;
    return g;
}

AXM_EXPORT void axm_graph_set_edge(void* p, int64_t u, int64_t v, int64_t w) {
    AxGraph* g = (AxGraph*)p;
    if (u < 0 || u >= g->n || v < 0 || v >= g->n) axm_trap("add_edge!: vertex out of range");
    g->w[u * g->n + v] = w;
}

static int64_t graph_edge(AxGraph* g, int64_t u, int64_t v) {
    return g->w[u * g->n + v];
}

AXM_EXPORT void* axm_bfs(void* p, int64_t s) {
    AxGraph* g = (AxGraph*)p;
    int64_t n = g->n;
    if (s < 0 || s >= n) axm_trap("bfs: source out of range");
    AxVec* dist = (AxVec*)axm_vec_fill(n, -1);
    AxVec* q = (AxVec*)axm_vec_new(n);
    dist->data[s] = 0;
    axm_vec_push(q, s);
    int64_t qi = 0;
    while (qi < q->len) {
        int64_t u = q->data[qi++];
        for (int64_t v = 0; v < n; ++v) {
            if (graph_edge(g, u, v) != AXM_NO_EDGE && dist->data[v] == -1) {
                dist->data[v] = dist->data[u] + 1;
                axm_vec_push(q, v);
            }
        }
    }
    return dist;
}

AXM_EXPORT void* axm_dfs(void* p, int64_t s) {
    AxGraph* g = (AxGraph*)p;
    int64_t n = g->n;
    if (s < 0 || s >= n) axm_trap("dfs: source out of range");
    char* seen = (char*)axm_alloc(n > 0 ? n : 1);
    AxVec* stack = (AxVec*)axm_vec_new(n);
    AxVec* res = (AxVec*)axm_vec_new(0);
    axm_vec_push(stack, s);
    while (stack->len > 0) {
        int64_t u = stack->data[--stack->len];
        if (seen[u]) continue;
        seen[u] = 1;
        axm_vec_push(res, u);
        for (int64_t v = n - 1; v >= 0; --v) {
            if (graph_edge(g, u, v) != AXM_NO_EDGE && !seen[v]) axm_vec_push(stack, v);
        }
    }
    return res;
}

static void graph_check_no_negative(AxGraph* g) {
    for (int64_t i = 0; i < g->n * g->n; ++i) {
        if (g->w[i] != AXM_NO_EDGE && g->w[i] < 0) axm_trap("dijkstra: graph has a negative-weight edge");
    }
}

AXM_EXPORT void* axm_dijkstra(void* p, int64_t s) {
    AxGraph* g = (AxGraph*)p;
    int64_t n = g->n;
    if (s < 0 || s >= n) axm_trap("dijkstra: source out of range");
    graph_check_no_negative(g);
    const int64_t INF = INT64_MAX;
    int64_t* dist = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    char* used = (char*)axm_alloc(n > 0 ? n : 1);
    for (int64_t i = 0; i < n; ++i) dist[i] = INF;
    dist[s] = 0;
    for (int64_t it = 0; it < n; ++it) {
        int64_t u = -1;
        for (int64_t i = 0; i < n; ++i) {
            if (!used[i] && dist[i] != INF && (u < 0 || dist[i] < dist[u])) u = i;
        }
        if (u < 0) break;
        used[u] = 1;
        for (int64_t v = 0; v < n; ++v) {
            int64_t w = graph_edge(g, u, v);
            if (w != AXM_NO_EDGE && dist[u] + w < dist[v]) dist[v] = dist[u] + w;
        }
    }
    AxVec* res = (AxVec*)axm_vec_new(n);
    for (int64_t i = 0; i < n; ++i) {
        if (dist[i] == INF) res->data[i] = 0;
        else res->data[i] = (int64_t)(uintptr_t)axm_opt_some(dist[i]);
    }
    res->len = n;
    return res;
}

AXM_EXPORT void* axm_bellman_ford(void* p, int64_t s) {
    AxGraph* g = (AxGraph*)p;
    int64_t n = g->n;
    if (s < 0 || s >= n) axm_trap("bellman_ford: source out of range");
    const int64_t INF = INT64_MAX;
    int64_t* dist = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    for (int64_t i = 0; i < n; ++i) dist[i] = INF;
    dist[s] = 0;
    for (int64_t it = 0; it < n - 1; ++it) {
        int changed = 0;
        for (int64_t u = 0; u < n; ++u) {
            if (dist[u] == INF) continue;
            for (int64_t v = 0; v < n; ++v) {
                int64_t w = graph_edge(g, u, v);
                if (w != AXM_NO_EDGE && dist[u] + w < dist[v]) { dist[v] = dist[u] + w; changed = 1; }
            }
        }
        if (!changed) break;
    }
    for (int64_t u = 0; u < n; ++u) {
        if (dist[u] == INF) continue;
        for (int64_t v = 0; v < n; ++v) {
            int64_t w = graph_edge(g, u, v);
            if (w != AXM_NO_EDGE && dist[u] + w < dist[v]) return NULL;
        }
    }
    AxVec* res = (AxVec*)axm_vec_new(n);
    for (int64_t i = 0; i < n; ++i) {
        res->data[i] = (dist[i] == INF) ? 0 : (int64_t)(uintptr_t)axm_opt_some(dist[i]);
    }
    res->len = n;
    return axm_opt_some((int64_t)(uintptr_t)res);
}

AXM_EXPORT void* axm_floyd(void* p) {
    AxGraph* g = (AxGraph*)p;
    int64_t n = g->n;
    const int64_t INF = INT64_MAX;
    int64_t* d = (int64_t*)axm_alloc((n > 0 ? n * n : 1) * (int64_t)sizeof(int64_t));
    for (int64_t i = 0; i < n; ++i) {
        for (int64_t j = 0; j < n; ++j) {
            if (i == j) d[i * n + j] = 0;
            else {
                int64_t w = graph_edge(g, i, j);
                d[i * n + j] = (w == AXM_NO_EDGE) ? INF : w;
            }
        }
    }
    for (int64_t k = 0; k < n; ++k) {
        for (int64_t i = 0; i < n; ++i) {
            if (d[i * n + k] == INF) continue;
            for (int64_t j = 0; j < n; ++j) {
                if (d[k * n + j] == INF) continue;
                int64_t cand = d[i * n + k] + d[k * n + j];
                if (cand < d[i * n + j]) d[i * n + j] = cand;
            }
        }
    }
    for (int64_t i = 0; i < n; ++i) if (d[i * n + i] < 0) return NULL;
    AxVec* outer = (AxVec*)axm_vec_new(n);
    for (int64_t i = 0; i < n; ++i) {
        AxVec* row = (AxVec*)axm_vec_new(n);
        for (int64_t j = 0; j < n; ++j) {
            row->data[j] = (d[i * n + j] == INF) ? 0 : (int64_t)(uintptr_t)axm_opt_some(d[i * n + j]);
        }
        row->len = n;
        axm_vec_push(outer, (int64_t)(uintptr_t)row);
    }
    return axm_opt_some((int64_t)(uintptr_t)outer);
}

AXM_EXPORT void* axm_topo_sort(void* p) {
    AxGraph* g = (AxGraph*)p;
    int64_t n = g->n;
    int64_t* indeg = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    for (int64_t u = 0; u < n; ++u)
        for (int64_t v = 0; v < n; ++v)
            if (graph_edge(g, u, v) != AXM_NO_EDGE) indeg[v]++;
    char* done = (char*)axm_alloc(n > 0 ? n : 1);
    AxVec* res = (AxVec*)axm_vec_new(0);
    for (int64_t it = 0; it < n; ++it) {
        int64_t pick = -1;
        for (int64_t v = 0; v < n; ++v) {
            if (!done[v] && indeg[v] == 0) { pick = v; break; }
        }
        if (pick < 0) return NULL;
        done[pick] = 1;
        axm_vec_push(res, pick);
        for (int64_t v = 0; v < n; ++v)
            if (graph_edge(g, pick, v) != AXM_NO_EDGE) indeg[v]--;
    }
    return axm_opt_some((int64_t)(uintptr_t)res);
}

static int cmp_i64_asc(const void* a, const void* b) {
    int64_t x = *(const int64_t*)a, y = *(const int64_t*)b;
    return x < y ? -1 : (x > y ? 1 : 0);
}

AXM_EXPORT void* axm_scc(void* p) {
    AxGraph* g = (AxGraph*)p;
    int64_t n = g->n;
    char* seen = (char*)axm_alloc(n > 0 ? n : 1);
    int64_t* order = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    int64_t olen = 0;
    int64_t* su = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    int64_t* sn = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    for (int64_t s = 0; s < n; ++s) {
        if (seen[s]) continue;
        int64_t top = 0;
        su[0] = s; sn[0] = 0; top = 1; seen[s] = 1;
        while (top > 0) {
            int64_t u = su[top - 1];
            int64_t v = sn[top - 1];
            while (v < n && !(graph_edge(g, u, v) != AXM_NO_EDGE && !seen[v])) ++v;
            if (v < n) {
                sn[top - 1] = v + 1;
                seen[v] = 1;
                su[top] = v; sn[top] = 0; top++;
            } else {
                top--;
                order[olen++] = u;
            }
        }
    }
    int64_t* comp = (int64_t*)axm_alloc((n > 0 ? n : 1) * (int64_t)sizeof(int64_t));
    for (int64_t i = 0; i < n; ++i) comp[i] = -1;
    AxVec* groups = (AxVec*)axm_vec_new(0);
    for (int64_t oi = olen - 1; oi >= 0; --oi) {
        int64_t start = order[oi];
        if (comp[start] != -1) continue;
        int64_t cid = groups->len;
        AxVec* members = (AxVec*)axm_vec_new(0);
        int64_t top = 0;
        su[top++] = start; comp[start] = cid;
        while (top > 0) {
            int64_t u = su[--top];
            axm_vec_push(members, u);
            for (int64_t v = n - 1; v >= 0; --v) {
                if (graph_edge(g, v, u) != AXM_NO_EDGE && comp[v] == -1) {
                    comp[v] = cid;
                    su[top++] = v;
                }
            }
        }
        qsort(members->data, (size_t)members->len, sizeof(int64_t), cmp_i64_asc);
        axm_vec_push(groups, (int64_t)(uintptr_t)members);
    }
    /* sort component groups by smallest vertex ascending */
    for (int64_t i = 1; i < groups->len; ++i) {
        int64_t cur = groups->data[i];
        int64_t curMin = ((AxVec*)(uintptr_t)cur)->data[0];
        int64_t j = i - 1;
        while (j >= 0) {
            int64_t prev = groups->data[j];
            int64_t prevMin = ((AxVec*)(uintptr_t)prev)->data[0];
            if (prevMin <= curMin) break;
            groups->data[j + 1] = prev;
            --j;
        }
        groups->data[j + 1] = cur;
    }
    return groups;
}

AXM_EXPORT int64_t axm_read_int(void) {
    int c;
    do {
        c = getchar();
    } while (c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\v' || c == '\f');
    if (c == EOF) axm_trap("read_int: unexpected end of input");
    int neg = 0;
    if (c == '+') {
        c = getchar();
    } else if (c == '-') {
        neg = 1;
        c = getchar();
    }
    if (!(c >= '0' && c <= '9')) axm_trap("read_int: malformed integer");
    uint64_t acc = 0;
    uint64_t limit = neg ? 9223372036854775808ULL : 9223372036854775807ULL;
    while (c >= '0' && c <= '9') {
        uint64_t d = (uint64_t)(c - '0');
        if (acc > (limit - d) / 10) axm_trap("read_int: integer out of range");
        acc = acc * 10 + d;
        c = getchar();
    }
    if (c != EOF) ungetc(c, stdin);
    if (neg) {
        if (acc == 9223372036854775808ULL) return INT64_MIN;
        return -(int64_t)acc;
    }
    return (int64_t)acc;
}

AXM_EXPORT int64_t axm_f64_to_i64(double x) {
    if (isnan(x) || isinf(x)) axm_trap("toInt: NaN or infinity");
    if (x < -9223372036854775808.0 || x >= 9223372036854775808.0) axm_trap("toInt: value out of Int range");
    return (int64_t)trunc(x);
}

/* ------------------------------------------------------------------ */
/* File I/O helpers (UTF-8 path / text content)                        */
/* ------------------------------------------------------------------ */

AXM_EXPORT const char* axm_read_file(const char* path) {
    if (!path) axm_trap("read_file: null path");
    FILE* f = fopen(path, "rb");
    if (!f) axm_trap("read_file: unable to open file");
    if (fseek(f, 0, SEEK_END) != 0) { fclose(f); axm_trap("read_file: unable to seek file"); }
    long sz = ftell(f);
    if (sz < 0) { fclose(f); axm_trap("read_file: unable to determine file size"); }
    rewind(f);
    char* buf = (char*)axm_alloc((int64_t)sz + 1);
    size_t got = fread(buf, 1, (size_t)sz, f);
    fclose(f);
    buf[got] = 0;
    return buf;
}

AXM_EXPORT void axm_write_file(const char* path, const char* content) {
    if (!path) axm_trap("write_file: null path");
    FILE* f = fopen(path, "wb");
    if (!f) axm_trap("write_file: unable to open file for writing");
    if (content) {
        size_t n = strlen(content);
        if (n > 0 && fwrite(content, 1, n, f) != n) { fclose(f); axm_trap("write_file: write failed"); }
    }
    if (fclose(f) != 0) axm_trap("write_file: close failed");
}

AXM_EXPORT int64_t axm_file_exists(const char* path) {
    if (!path) return 0;
    FILE* f = fopen(path, "rb");
    if (!f) return 0;
    fclose(f);
    return 1;
}
