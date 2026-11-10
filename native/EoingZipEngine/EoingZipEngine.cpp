// EoingZipEngine.cpp -- native 7-Zip adapter (official C API, statically linked)
//
// Purpose: keep the password out of the process command line, environment
// variables and temp files. 7z.exe accepts the password only through the -p
// argument and offers no console prompt (measured: see
// deploy/output/engine-password-probe.json), so the CLI path cannot remove the
// password from the command line.
//
// 7z.dll does not export the C API (verified with dumpbin /exports: only
// CreateObject, CreateDecoder, CreateEncoder and codec helpers are exported).
// The C API lives in the official source that ships with the product
// (7z2606-src.tar.xz, C/7zArcIn.c and friends). This adapter compiles those
// official C sources into the product so the API is available locally.
//
// 7-Zip is public domain.
//
// Exported API:
//   EoingZipList(archivePath, outJson)                        - item listing
//   EoingZipExtractAll(archivePath, destPath, outJson)         - full extract
//
// The C API has no password callback, so encrypted archives are handled by the
// managed layer through the 7z.dll COM path (see SevenZipLibrary.cs).

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <algorithm>
#include <cwctype>
#include <string>
#include <vector>

#include "7z.h"
#include "7zAlloc.h"
#include "7zTypes.h"
#include "7zFile.h"
#include "7zCrc.h"

// The official C sources expect the CRC table to be generated before use.
// Without it every CRC check fails and archives look corrupt.
extern "C" void Z7_FASTCALL CrcGenerateTable(void);

namespace {

// Generates the CRC table once, before the first archive is opened.
void EnsureCrcTable()
{
  static bool initialized = false;
  if (initialized) return;
  CrcGenerateTable();
  initialized = true;
}

// ---- allocation (identical to the official 7zAlloc.c) ----
void *SzAllocImp(ISzAllocPtr p, size_t size) {
  (void)p;
  if (size == 0) return nullptr;
  return ::operator new(size);
}

void SzFreeImp(ISzAllocPtr p, void *address) {
  (void)p;
  if (address) ::operator delete(address);
}

ISzAlloc g_Alloc = {SzAllocImp, SzFreeImp};

// ---- ILookInStream over an in-memory image of the archive ----
// The C API (SzArEx_Open / SzArEx_Extract) takes an ILookInStream whose Look
// must return the current buffer and whose Skip must advance the position.
// The official C sources read the archive through that interface, so the
// adapter keeps the archive in memory and serves Look from it.
// (Official source C/7zTypes.h: Z7_C_IFACE_DECL(ILookInStream))

// The vtable pointer passed to the callbacks is the address of the vt member,
// so vt must be the first member: the container can then be recovered from the
// vtable pointer by a plain cast.
struct CMemoryInStream {
  ILookInStream vt;
  std::vector<unsigned char> data;
  size_t position;
};

static SRes LookImpl(ILookInStreamPtr p, const void **buf, size_t *size) {
  auto *self = const_cast<CMemoryInStream *>(reinterpret_cast<const CMemoryInStream *>(p));
  if (!self) return SZ_ERROR_FAIL;
  if (self->position > self->data.size()) {
    *buf = nullptr;
    *size = 0;
    return SZ_ERROR_FAIL;
  }

  // The official LookToRead2 rule: the returned size never exceeds the
  // requested size, and the buffer points at the current position.
  size_t available = self->data.size() - self->position;
  if (*size > available) *size = available;
  *buf = self->data.data() + self->position;
  return SZ_OK;
}

static SRes SkipImpl(ILookInStreamPtr p, size_t offset) {
  auto *self = const_cast<CMemoryInStream *>(reinterpret_cast<const CMemoryInStream *>(p));
  if (!self) return SZ_ERROR_FAIL;
  self->position += offset;
  if (self->position > self->data.size()) self->position = self->data.size();
  return SZ_OK;
}

static SRes ReadImpl(ILookInStreamPtr p, void *buf, size_t *size) {
  auto *self = const_cast<CMemoryInStream *>(reinterpret_cast<const CMemoryInStream *>(p));
  if (!self) return SZ_ERROR_FAIL;
  if (self->position > self->data.size()) {
    *size = 0;
    return SZ_ERROR_FAIL;
  }
  const size_t available = self->data.size() - self->position;
  const size_t toCopy = (*size < available) ? *size : available;
  if (toCopy > 0) ::memcpy(buf, self->data.data() + self->position, toCopy);
  self->position += toCopy;
  *size = toCopy;
  return SZ_OK;
}

static SRes SeekImpl(ILookInStreamPtr p, Int64 *pos, ESzSeek origin) {
  auto *self = const_cast<CMemoryInStream *>(reinterpret_cast<const CMemoryInStream *>(p));
  if (!self) return SZ_ERROR_FAIL;

  // The official code seeks with SZ_SEEK_CUR and a relative offset of 0 after
  // reading the header, so the relative offset must be applied to the current
  // position.
  Int64 target = 0;
  if (origin == SZ_SEEK_SET) target = *pos;
  else if (origin == SZ_SEEK_CUR) target = static_cast<Int64>(self->position) + *pos;
  else if (origin == SZ_SEEK_END) target = static_cast<Int64>(self->data.size()) + *pos;
  else return SZ_ERROR_FAIL;

  if (target < 0) return SZ_ERROR_FAIL;
  self->position = static_cast<size_t>(target);
  *pos = target;
  return SZ_OK;
}

// Reads the archive into memory and prepares the stream vtable.
bool OpenLookInStream(const wchar_t *archivePath, CMemoryInStream &out)
{
  HANDLE handle = ::CreateFileW(archivePath, GENERIC_READ, FILE_SHARE_READ, nullptr,
                                OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
  if (handle == INVALID_HANDLE_VALUE) return false;

  LARGE_INTEGER size;
  size.QuadPart = 0;
  if (!::GetFileSizeEx(handle, &size)) {
    ::CloseHandle(handle);
    return false;
  }

  out.data.resize(static_cast<size_t>(size.QuadPart));
  out.position = 0;

  size_t total = 0;
  while (total < out.data.size()) {
    DWORD read = 0;
    const size_t remaining = out.data.size() - total;
    const DWORD chunk = static_cast<DWORD>(remaining > 0x10000000u ? 0x10000000u : remaining);
    if (!::ReadFile(handle, out.data.data() + total, chunk, &read, nullptr) || read == 0) {
      ::CloseHandle(handle);
      return false;
    }
    total += read;
  }

  ::CloseHandle(handle);

  out.vt.Look = &LookImpl;
  out.vt.Skip = &SkipImpl;
  out.vt.Read = &ReadImpl;
  out.vt.Seek = &SeekImpl;
  return true;
}

// ---- text helpers ----
std::string Utf16ToUtf8(const UInt16 *text) {
  if (!text) return std::string();
  const int needed = ::WideCharToMultiByte(CP_UTF8, 0, reinterpret_cast<LPCWSTR>(text), -1,
                                           nullptr, 0, nullptr, nullptr);
  if (needed <= 1) return std::string();
  std::vector<char> buffer(static_cast<size_t>(needed));
  ::WideCharToMultiByte(CP_UTF8, 0, reinterpret_cast<LPCWSTR>(text), -1,
                        buffer.data(), needed, nullptr, nullptr);
  return std::string(buffer.data());
}

std::wstring Utf8ToUtf16(const std::string &value) {
  if (value.empty()) return std::wstring();
  const int needed = ::MultiByteToWideChar(CP_UTF8, 0, value.c_str(), -1, nullptr, 0);
  if (needed <= 1) return std::wstring();
  std::vector<wchar_t> buffer(static_cast<size_t>(needed));
  ::MultiByteToWideChar(CP_UTF8, 0, value.c_str(), -1, buffer.data(), needed);
  return std::wstring(buffer.data());
}

std::string EscapeJson(const std::string &value) {
  std::string out;
  out.reserve(value.size() + 8);
  for (unsigned char ch : value) {
    switch (ch) {
      case '"': out += "\\\""; break;
      case '\\': out += "\\\\"; break;
      case '\n': out += "\\n"; break;
      case '\r': out += "\\r"; break;
      case '\t': out += "\\t"; break;
      default:
        if (ch < 0x20) {
          char buf[8];
          ::snprintf(buf, sizeof(buf), "\\u%04X", ch);
          out += buf;
        } else {
          out += static_cast<char>(ch);
        }
    }
  }
  return out;
}

// ---- path safety ----
// Splits a relative path into its segments.
std::vector<std::wstring> SplitSegments(const std::wstring &path) {
  std::vector<std::wstring> segments;
  std::wstring current;
  for (wchar_t ch : path) {
    if (ch == L'/' || ch == L'\\') {
      if (!current.empty()) segments.push_back(current);
      current.clear();
    } else {
      current.push_back(ch);
    }
  }
  if (!current.empty()) segments.push_back(current);
  return segments;
}

// Rejects entries that would write outside the destination folder or that
// Windows cannot represent safely.
bool IsSafeRelativePath(const std::wstring &path) {
  if (path.empty()) return false;
  if (path.find(L"..") != std::wstring::npos) return false;
  if (path.find(L":") != std::wstring::npos) return false;   // ADS and drive letters
  if (path[0] == L'/' || path[0] == L'\\') return false;      // absolute
  if (path.find(L'\0') != std::wstring::npos) return false;

  // Windows reserved device names, with or without an extension.
  static const wchar_t *reserved[] = {L"CON", L"PRN", L"AUX", L"NUL",
                                      L"COM1", L"COM2", L"COM3", L"COM4", L"COM5",
                                      L"COM6", L"COM7", L"COM8", L"COM9",
                                      L"LPT1", L"LPT2", L"LPT3", L"LPT4", L"LPT5",
                                      L"LPT6", L"LPT7", L"LPT8", L"LPT9"};
  for (const auto &segment : SplitSegments(path)) {
    if (segment.empty()) continue;
    std::wstring base = segment.substr(0, segment.find(L'.'));
    std::transform(base.begin(), base.end(), base.begin(), ::towupper);
    for (const auto *name : reserved) {
      if (base == name) return false;
    }
    // Trailing dot or space is not representable on Windows.
    if (segment.back() == L'.' || segment.back() == L' ') return false;
  }
  return true;
}

// Windows compares names case-insensitively, so two entries that differ only
// by case would overwrite each other.
bool HasCaseInsensitiveConflict(const std::vector<std::wstring> &paths) {
  std::vector<std::wstring> lowered;
  lowered.reserve(paths.size());
  for (const auto &path : paths) {
    std::wstring copy = path;
    std::transform(copy.begin(), copy.end(), copy.begin(), ::towlower);
    for (const auto &existing : lowered) {
      if (existing == copy) return true;
    }
    lowered.push_back(copy);
  }
  return false;
}

void CreateParentDirs(const std::wstring &filePath) {
  const size_t sep = filePath.find_last_of(L'\\');
  if (sep == std::wstring::npos) return;
  ::CreateDirectoryW(filePath.substr(0, sep).c_str(), nullptr);
}

}  // namespace

extern "C" {

// Lists the archive entries as JSON.
__declspec(dllexport) int __cdecl EoingZipList(const wchar_t *archivePath, char **outJson) {
  if (outJson) *outJson = nullptr;
  if (!archivePath || !outJson) return 1;

  CMemoryInStream stream;
  EnsureCrcTable();
  if (!OpenLookInStream(archivePath, stream)) {
    return 2;
  }

  ILookInStream *inStream = &stream.vt;

  CSzArEx db;
  SzArEx_Init(&db);

  const SRes openRes = SzArEx_Open(&db, inStream, &g_Alloc, &g_Alloc);
  if (openRes != SZ_OK) {
    // The official C API in 7zArcIn.c implements the 7z container only
    // (it checks the '7z' signature). Other containers are handled by the
    // 7z.dll COM path in the managed layer.
    char *err = static_cast<char *>(std::malloc(256));
    if (err) {
      std::snprintf(err, 256, "SZ_AR_EX_OPEN_FAILED=%d;HDR=%02X%02X%02X%02X%02X%02X;POS=%zu;SIZE=%zu",
                    static_cast<int>(openRes),
                    stream.data.size() > 0 ? stream.data[0] : 0,
                    stream.data.size() > 1 ? stream.data[1] : 0,
                    stream.data.size() > 2 ? stream.data[2] : 0,
                    stream.data.size() > 3 ? stream.data[3] : 0,
                    stream.data.size() > 4 ? stream.data[4] : 0,
                    stream.data.size() > 5 ? stream.data[5] : 0,
                    stream.position, stream.data.size());
      *outJson = err;
    }
    SzArEx_Free(&db, &g_Alloc);
    return 2;
  }

  std::string json = "{\"numFiles\":" + std::to_string(db.NumFiles) + ",\"items\":[";
  for (UInt32 i = 0; i < db.NumFiles; i++) {
    const size_t len = SzArEx_GetFileNameUtf16(&db, i, nullptr);
    std::vector<UInt16> buffer(len);
    if (len > 0) SzArEx_GetFileNameUtf16(&db, i, buffer.data());
    const std::string utf8 = Utf16ToUtf8(buffer.data());

    // The official API reports the entry path with forward slashes.
    // Windows uses backslashes, so normalize it here.
    std::string windowsPath = utf8;
    for (auto &ch : windowsPath) {
      if (ch == '/') ch = '\\';
    }

    if (i > 0) json += ",";
    json += "{\"path\":\"" + EscapeJson(windowsPath) + "\"";
    json += ",\"size\":" + std::to_string(SzArEx_GetFileSize(&db, i));
    json += std::string(",\"dir\":") + (SzArEx_IsDir(&db, i) ? "true" : "false");
    json += "}";
  }
  json += "]}";

  char *out = static_cast<char *>(std::malloc(json.size() + 1));
  if (!out) {
    SzArEx_Free(&db, &g_Alloc);
    return 3;
  }
  std::memcpy(out, json.c_str(), json.size() + 1);
  *outJson = out;

  SzArEx_Free(&db, &g_Alloc);
  return 0;
}

// Extracts every entry.
__declspec(dllexport) int __cdecl EoingZipExtractAll(const wchar_t *archivePath,
                                                      const wchar_t *destPath,
                                                      char **outJson) {
  if (outJson) *outJson = nullptr;
  if (!archivePath || !destPath || !outJson) return 1;

  CMemoryInStream stream;
  EnsureCrcTable();
  if (!OpenLookInStream(archivePath, stream)) {
    return 2;
  }

  ILookInStream *inStream = &stream.vt;

  CSzArEx db;
  SzArEx_Init(&db);

  const SRes openRes = SzArEx_Open(&db, inStream, &g_Alloc, &g_Alloc);
  if (openRes != SZ_OK) {
    SzArEx_Free(&db, &g_Alloc);
    return 2;
  }

  ::CreateDirectoryW(destPath, nullptr);

  // Collect the entry paths first so a case-only name conflict can be
  // detected before anything is written.
  std::vector<std::wstring> entryPaths;
  for (UInt32 i = 0; i < db.NumFiles; i++) {
    const size_t len = SzArEx_GetFileNameUtf16(&db, i, nullptr);
    std::vector<UInt16> buffer(len);
    if (len > 0) SzArEx_GetFileNameUtf16(&db, i, buffer.data());
    entryPaths.push_back(Utf8ToUtf16(Utf16ToUtf8(buffer.data())));
  }

  if (HasCaseInsensitiveConflict(entryPaths)) {
    SzArEx_Free(&db, &g_Alloc);
    return 6;  // two entries would overwrite each other
  }

  std::string json = "{\"files\":[";
  bool first = true;
  long long totalBytes = 0;

  for (UInt32 i = 0; i < db.NumFiles; i++) {
    const size_t len = SzArEx_GetFileNameUtf16(&db, i, nullptr);
    std::vector<UInt16> buffer(len);
    if (len > 0) SzArEx_GetFileNameUtf16(&db, i, buffer.data());
    const std::string utf8 = Utf16ToUtf8(buffer.data());
    const std::wstring relative = Utf8ToUtf16(utf8);
    if (!IsSafeRelativePath(relative)) {
      SzArEx_Free(&db, &g_Alloc);
      return 5;  // unsafe path: abort
    }

    std::wstring target(destPath);
    if (!target.empty() && target.back() != L'\\') target += L'\\';
    target += relative;

    if (SzArEx_IsDir(&db, i)) {
      ::CreateDirectoryW(target.c_str(), nullptr);
      continue;
    }

    CreateParentDirs(target);

    // An existing file is never overwritten without an explicit decision.
    // The caller can rename the destination folder instead.
    if (GetFileAttributesW(target.c_str()) != INVALID_FILE_ATTRIBUTES) {
      SzArEx_Free(&db, &g_Alloc);
      return 7;  // existing file: do not overwrite
    }

    UInt32 blockIndex = 0;
    unsigned char *outBuffer = nullptr;
    size_t outBufferSize = 0;
    size_t offset = 0;
    size_t outSizeProcessed = 0;

    const SRes extractRes = SzArEx_Extract(&db, inStream, i, &blockIndex, &outBuffer, &outBufferSize,
                                            &offset, &outSizeProcessed, &g_Alloc, &g_Alloc);
    if (extractRes != SZ_OK) {
      if (outBuffer) g_Alloc.Free(&g_Alloc, outBuffer);
      SzArEx_Free(&db, &g_Alloc);
      return 4;
    }

    HANDLE file = ::CreateFileW(target.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW,
                                FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file != INVALID_HANDLE_VALUE) {
      DWORD written = 0;
      if (outSizeProcessed > 0) {
        ::WriteFile(file, outBuffer + offset, static_cast<DWORD>(outSizeProcessed), &written, nullptr);
      }
      ::CloseHandle(file);
      totalBytes += static_cast<long long>(outSizeProcessed);
    }

    if (!first) json += ",";
    first = false;
    json += "{\"path\":\"" + EscapeJson(utf8) + "\",\"size\":" +
            std::to_string(SzArEx_GetFileSize(&db, i)) + "}";

    if (outBuffer) {
      g_Alloc.Free(&g_Alloc, outBuffer);
      outBuffer = nullptr;
    }
  }

  json += "],\"totalBytes\":" + std::to_string(totalBytes) + "}";

  char *out = static_cast<char *>(std::malloc(json.size() + 1));
  if (!out) {
    SzArEx_Free(&db, &g_Alloc);
    return 3;
  }
  std::memcpy(out, json.c_str(), json.size() + 1);
  *outJson = out;

  SzArEx_Free(&db, &g_Alloc);
  return 0;
}

}  // extern "C"

BOOL APIENTRY DllMain(HMODULE, DWORD, LPVOID) { return TRUE; }
