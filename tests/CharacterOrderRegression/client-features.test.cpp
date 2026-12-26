#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <cassert>
#include <cstdio>
#include "../../100CN/02-开发源码/客户端组件/native/client_runtime/client_features.h"

int main()
{
    auto image=static_cast<BYTE*>(VirtualAlloc(nullptr,0xB945000,MEM_RESERVE|MEM_COMMIT,PAGE_READWRITE));assert(image);
    ClientFeatures::Start(image);
    *reinterpret_cast<LONG*>(image+0xA0CBEA8)=60;
    ClientFeatures::Tick(nullptr);
    assert(!ClientFeatures::imeProfile&&!ClientFeatures::duelProfile&&*reinterpret_cast<LONG*>(image+0xA0CBEA8)==60);
    const BYTE flush[]={0xFF,0x15,0xE2,0x97,0xF5,0x01,0x41,0x2B,0x46,0x34,0x3B,0x05,0x08,0x93,0xEA,0x04,0x76,0x12};
    const BYTE setter[]={0xC7,0x05,0xB6,0x2E,0xEA,0x04,0x3C,0,0,0,0xC3};
    memcpy(image+0x5222B90,flush,sizeof flush);memcpy(image+0x5228FC0+40,setter,sizeof setter);
    assert(ClientFeatures::Signatures()&&ClientFeatures::duelProfile);
    ClientFeatures::Tick(nullptr);assert(*reinterpret_cast<LONG*>(image+0xA0CBEA8)==16);
    ClientFeatures::duel=0;ClientFeatures::Tick(nullptr);assert(*reinterpret_cast<LONG*>(image+0xA0CBEA8)==60);
    *reinterpret_cast<LONG*>(image+0xA0CBEA8)=33;ClientFeatures::duel=1;ClientFeatures::Tick(nullptr);
    assert(*reinterpret_cast<LONG*>(image+0xA0CBEA8)==33);
    BYTE manager[128]{},edit[2048]{},vtable[80]{};
    *reinterpret_cast<BYTE**>(image+0xA2710F8)=manager;*reinterpret_cast<BYTE**>(manager+0x60)=edit;
    *reinterpret_cast<DWORD*>(image+0xA0C6B4C)=99;*reinterpret_cast<DWORD*>(edit+0x160)=99;
    *reinterpret_cast<BYTE**>(edit)=vtable;*reinterpret_cast<BYTE**>(vtable+0x40)=image+0x50F8420;
    *reinterpret_cast<int*>(image+0xA0CBEB8)=800;*reinterpret_cast<int*>(image+0xA0CBEBC)=600;
    *reinterpret_cast<int*>(edit+1120)=200;*reinterpret_cast<int*>(edit+1124)=300;
    HWND window=CreateWindowExW(0,L"STATIC",L"",WS_POPUP,0,0,1600,1200,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);assert(window);
    POINT p{};int line=0;assert(ClientFeatures::Position(window,p,line)&&p.x==400&&p.y==600&&line==32);
    *reinterpret_cast<DWORD*>(image+0xA0C6B4C)=0xFFFFFFFF;assert(!ClientFeatures::Position(window,p,line));
    ClientFeatures::Stop();DestroyWindow(window);VirtualFree(image,0,MEM_RELEASE);
    std::puts("PASS component fixtures: unmatched image, exact interval, restore, custom interval preservation, scaled native caret, no-focus rejection");
}
