#pragma once
#include <imm.h>
#include <vector>
#include <utility>
#include <algorithm>
#pragma comment(lib,"imm32.lib")

// Worker-owned preferences; UI-tree reads only occur on the game's window thread.
// Profile offsets describe the supported 37.9 image. Every write additionally
// requires the exact nearby instruction signatures, independent of the PE stamp.
namespace ClientFeatures {
static BYTE* base=nullptr;
static wchar_t file[MAX_PATH]{};
static volatile LONG ime=1,duel=1,shortcuts=1,hud=1,rapid=0;
static bool imeProfile=false,duelProfile=false,changedInterval=false,composing=false;
static HWND attached=nullptr;
static WNDPROC previous=nullptr;
static ULONGLONG reloadAt=0,editSeen=0,repeatAt=0;
static DWORD lastInput=0xFFFFFFFF;
static int repeatKey='X';
template<class T> static T& At(size_t offset){return *reinterpret_cast<T*>(base+offset);}
template<class T> static T Read(BYTE* p,size_t offset){return *reinterpret_cast<T*>(p+offset);}
static bool Signatures()
{
    __try {
        const BYTE notify[]={0x40,0x53,0x57,0x41,0x56,0x41,0x57,0x48,0x81,0xEC,0x68,0x02,0,0};
        const BYTE dispatch[]={0x48,0x89,0x5C,0x24,0x08,0x48,0x89,0x74,0x24,0x10,0x57,0x48,0x83,0xEC,0x20,0x80,0x79,0x08,0};
        imeProfile=!memcmp(base+0x514A960,notify,sizeof notify)&&!memcmp(base+0x514AE10,dispatch,sizeof dispatch);
        const BYTE flush[]={0xFF,0x15,0xE2,0x97,0xF5,0x01,0x41,0x2B,0x46,0x34,0x3B,0x05,0x08,0x93,0xEA,0x04,0x76,0x12};
        const BYTE setter[]={0xC7,0x05,0xB6,0x2E,0xEA,0x04,0x3C,0,0,0,0xC3};
        duelProfile=!memcmp(base+0x5222B90,flush,sizeof flush)&&!memcmp(base+0x5228FC0+40,setter,sizeof setter);
        return imeProfile||duelProfile;
    } __except(EXCEPTION_EXECUTE_HANDLER){imeProfile=duelProfile=false;return false;}
}
static BYTE* FindInput()
{
    BYTE* manager=At<BYTE*>(0xA2710F8);
    if(!manager)return nullptr;
    BYTE* root=Read<BYTE*>(manager,0x60);
    for(int n=0;root&&n<64;n++){
        BYTE* parent=Read<BYTE*>(root,0xB0);BYTE* counter=Read<BYTE*>(root,0xB8);
        if(!parent||!counter||Read<int>(counter,8)<=0)break;root=parent;
    }
    const auto focus=At<DWORD>(0xA0C6B4C);if(focus==0xFFFFFFFF)return nullptr;
    std::vector<std::pair<BYTE*,unsigned>> todo;todo.emplace_back(root,0);
    for(unsigned budget=0;!todo.empty()&&budget<60000;budget++){
        auto item=todo.back();todo.pop_back();BYTE* p=item.first;
        if(!p||item.second>64)continue;
        if(Read<DWORD>(p,0x160)==focus)return p;
        BYTE* head=Read<BYTE*>(p,0xC8);if(!head)continue;
        auto count=std::min<size_t>(Read<size_t>(p,0xD0),60000-budget);
        for(BYTE* node=Read<BYTE*>(head,0);node&&node!=head&&count--;node=Read<BYTE*>(node,0))
            if(todo.size()<60000)todo.emplace_back(Read<BYTE*>(node,0x10),item.second+1);
    }
    return nullptr;
}
static bool PositionCore(HWND window,POINT& point,int& height)
{
    BYTE* edit=FindInput();if(!edit)return false;
    int width=At<int>(0xA0CBEB8),h=At<int>(0xA0CBEBC);RECT client{};
    if(width<=0||h<=0||!GetClientRect(window,&client)||client.bottom<=0)return false;
    BYTE* proc=Read<BYTE*>(Read<BYTE*>(edit,0),0x40);
    int x=Read<int>(edit,0xA4),y=Read<int>(edit,0xA8),offset=0;
    if(proc==base+0x51737B0)offset=1304;
    else if(proc==base+0x50F8420||proc==base+0x3875620)offset=1120;
    if(offset){int cx=Read<int>(edit,offset),cy=Read<int>(edit,offset+4);if(cx>=0&&cx<=width&&cy>0&&cy<=h){x=cx;y=cy;}}
    if(x<0||y<0||x>width||y>h)return false;
    point={MulDiv(x,client.right,width),MulDiv(y,client.bottom,h)};height=std::max(1,MulDiv(16,client.bottom,h));return true;
}
static bool Position(HWND window,POINT& point,int& height)
{__try{return PositionCore(window,point,height);}__except(EXCEPTION_EXECUTE_HANDLER){imeProfile=false;return false;}}
static void Place(HWND window)
{
    POINT p{};int height=0;if(!Position(window,p,height))return;
    HIMC context=ImmGetContext(window);if(!context)return;
    COMPOSITIONFORM composition{};composition.dwStyle=CFS_POINT;composition.ptCurrentPos=p;ImmSetCompositionWindow(context,&composition);
    CANDIDATEFORM candidate{};candidate.dwStyle=CFS_EXCLUDE;candidate.ptCurrentPos=p;candidate.rcArea={p.x,p.y,p.x+1,p.y+height};ImmSetCandidateWindow(context,&candidate);
    ImmReleaseContext(window,context);
}
static void Prepare(HWND window,UINT message)
{
    POINT p{};int h=0;ULONGLONG now=GetTickCount64();bool editing=Position(window,p,h);
    __try{
        DWORD focus=At<DWORD>(0xA0C6B4C);if(focus!=lastInput){editSeen=0;lastInput=focus;}
        if(editing&&At<BYTE>(0xA8697C6))editSeen=now;
        bool allowed=editing&&editSeen!=0&&now-editSeen<250;
        if(allowed&&message==WM_IME_STARTCOMPOSITION){At<BYTE>(0xA8697C6)=1;if(At<wchar_t>(0xA87A7E0))At<BYTE>(0xA8697C4)=0;}
        if(composing&&allowed)At<BYTE>(0xA8697C6)=1;
    }__except(EXCEPTION_EXECUTE_HANDLER){imeProfile=false;}
}
static LRESULT CALLBACK WindowProc(HWND h,UINT m,WPARAM w,LPARAM l)
{
    if(!ime||!imeProfile)return CallWindowProcW(previous,h,m,w,l);
    if(m==WM_IME_STARTCOMPOSITION){Prepare(h,m);composing=true;}
    if(m==WM_KEYDOWN&&w==VK_RETURN&&!composing)CallWindowProcW(previous,h,WM_IME_NOTIFY,IMN_CLOSECANDIDATE,0);
    if(m==WM_IME_REQUEST&&w==IMR_QUERYCHARPOSITION&&l){
        auto out=reinterpret_cast<IMECHARPOSITION*>(l);POINT p{};int height=0;
        if(out->dwSize>=sizeof(*out)&&Position(h,p,height)){
            RECT rect{};GetClientRect(h,&rect);MapWindowPoints(h,nullptr,&p,1);MapWindowPoints(h,nullptr,reinterpret_cast<POINT*>(&rect),2);
            out->pt=p;out->cLineHeight=height;out->rcDocument=rect;return TRUE;}
    }
    if(m==WM_IME_COMPOSITION)Prepare(h,m);
    LRESULT result=CallWindowProcW(previous,h,m,w,l);
    if(m==WM_IME_ENDCOMPOSITION){composing=false;CallWindowProcW(previous,h,WM_IME_NOTIFY,IMN_CLOSECANDIDATE,0);}
    if(m==WM_IME_STARTCOMPOSITION||m==WM_IME_COMPOSITION||m==WM_IME_NOTIFY)Place(h);
    return result;
}
static void Start(BYTE* image)
{
    base=image;GetModuleFileNameW(nullptr,file,MAX_PATH);wchar_t* slash=wcsrchr(file,L'\\');
    if(slash)wcscpy_s(slash+1,MAX_PATH-(slash+1-file),L"100Plugins\\client-features.ini");
}
static void Tick(HWND window)
{
    if(!base)return;ULONGLONG now=GetTickCount64();
    if(now>=reloadAt){
        reloadAt=now+1000;ime=GetPrivateProfileIntW(L"Features",L"Ime",1,file)!=0;duel=GetPrivateProfileIntW(L"Features",L"Duel",1,file)!=0;
        shortcuts=GetPrivateProfileIntW(L"Features",L"Shortcuts",1,file)!=0;hud=GetPrivateProfileIntW(L"Features",L"Hud",1,file)!=0;
        rapid=GetPrivateProfileIntW(L"Features",L"Rapid",0,file)!=0;repeatKey=GetPrivateProfileIntW(L"Features",L"RapidKey",'X',file);Signatures();
    }
    if(duelProfile){auto interval=reinterpret_cast<volatile LONG*>(base+0xA0CBEA8);
        if(duel){if(InterlockedCompareExchange(interval,16,60)==60)changedInterval=true;}
        else if(changedInterval){InterlockedCompareExchange(interval,60,16);changedInterval=false;}}
    if(ime&&imeProfile&&!attached&&window){DWORD pid=0;GetWindowThreadProcessId(window,&pid);
        if(pid==GetCurrentProcessId()){SetLastError(0);previous=reinterpret_cast<WNDPROC>(GetWindowLongPtrW(window,GWLP_WNDPROC));auto old=reinterpret_cast<WNDPROC>(SetWindowLongPtrW(window,GWLP_WNDPROC,reinterpret_cast<LONG_PTR>(WindowProc)));
            if(old){previous=old;attached=window;}}}
}
static bool Editing()
{__try{return !imeProfile||At<BYTE>(0xA8697C6)!=0;}__except(EXCEPTION_EXECUTE_HANDLER){return true;}}
static void Repeat(HWND window,bool gameReady)
{
    // Only one explicitly selected alphanumeric key. Chat, focus changes,
    // modifiers and settings panels suspend it; no system-wide key injection.
    ULONGLONG now=GetTickCount64();bool key=(repeatKey>='A'&&repeatKey<='Z')||(repeatKey>='0'&&repeatKey<='9');
    GUITHREADINFO gui{sizeof(gui)};DWORD thread=window?GetWindowThreadProcessId(window,nullptr):0;
    if(!thread||!GetGUIThreadInfo(thread,&gui)||gui.hwndMenuOwner||gui.hwndMoveSize||(gui.flags&GUI_INMENUMODE)||gui.hwndCaret||(gui.hwndCapture&&gui.hwndCapture!=window))gameReady=false;
    if(!rapid||!gameReady||Editing()||!key||GetAsyncKeyState(VK_CONTROL)<0||GetAsyncKeyState(VK_MENU)<0||GetAsyncKeyState(VK_SHIFT)<0||GetAsyncKeyState(repeatKey)>=0){repeatAt=0;return;}
    if(!repeatAt){repeatAt=now+150;return;}if(now<repeatAt)return;repeatAt=now+80;
    LPARAM scan=MapVirtualKeyW(repeatKey,MAPVK_VK_TO_VSC)<<16;
    PostMessageW(window,WM_KEYUP,repeatKey,scan|0xC0000001);PostMessageW(window,WM_KEYDOWN,repeatKey,scan|1);
}
static void Stop()
{
    if(attached&&IsWindow(attached)&&reinterpret_cast<WNDPROC>(GetWindowLongPtrW(attached,GWLP_WNDPROC))==WindowProc)
        SetWindowLongPtrW(attached,GWLP_WNDPROC,reinterpret_cast<LONG_PTR>(previous));
    attached=nullptr;
    if(base&&changedInterval)InterlockedCompareExchange(reinterpret_cast<volatile LONG*>(base+0xA0CBEA8),60,16);
    changedInterval=false;
}
}
