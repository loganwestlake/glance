// Compile-check shim ONLY: lets MinGW's older Windows headers parse the credential provider on Linux.
// The real build uses MSVC and the Windows SDK (see .github/workflows/build.yml).
#pragma once
// libstdc++ uses names like __in internally: pull in the standard headers before the SAL stand-ins below.
#include <map>
#include <memory>
#include <new>
#include <string>
#include <tuple>
#include <utility>
#include <vector>
#define STRSAFE_NO_DEPRECATE
#include <windows.h>
#include <sal.h>
#include <intsafe.h>
#ifndef __in
#define __in
#endif
#ifndef __deref_out
#define __deref_out
#endif
#ifndef __in_opt
#define __in_opt
#endif
#ifndef __out
#define __out
#endif
#ifndef __override
#define __override
#endif
#ifndef _Outptr_result_nullonfailure_
#define _Outptr_result_nullonfailure_
#endif
#ifndef _Outptr_result_maybenull_
#define _Outptr_result_maybenull_
#endif
#ifndef _COM_Outptr_
#define _COM_Outptr_
#endif
#ifndef _Out_writes_bytes_
#define _Out_writes_bytes_(x)
#endif
#ifndef _Outptr_result_bytebuffer_
#define _Outptr_result_bytebuffer_(x)
#endif
#ifndef _Deref_out_range_
#define _Deref_out_range_(a, b)
#endif
#ifndef _Inout_
#define _Inout_
#endif
inline HRESULT SizeTToUShort(size_t v, USHORT* out) { if (v > 0xFFFF) return E_INVALIDARG; *out = (USHORT)v; return S_OK; }
#include <initguid.h>
#include <credentialprovider.h>
#ifndef CPFG_CREDENTIAL_PROVIDER_LOGO
DEFINE_GUID(CPFG_CREDENTIAL_PROVIDER_LOGO, 0x2d837775, 0xf6cd, 0x464e, 0xa7, 0x45, 0x48, 0x2f, 0xd0, 0xb4, 0x74, 0x93);
DEFINE_GUID(CPFG_CREDENTIAL_PROVIDER_LABEL, 0x286bbff3, 0xbad4, 0x438f, 0xb0, 0x07, 0x79, 0xb7, 0x26, 0x7c, 0x3d, 0x48);
#endif
#ifndef CRED_PACK_WOW_BUFFER
#define CRED_PACK_WOW_BUFFER 0x2
#endif
