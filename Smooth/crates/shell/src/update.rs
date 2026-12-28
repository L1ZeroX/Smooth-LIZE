//! Only install a user-confirmed, signed, complete Smooth LIZE package.
use crate::jobs::{Link, Msg};
use smooth_core::release::{self, Release, Version, REPO};
use smooth_platform::{util::{thread, sha256},web};
use std::{fs,io::{Read, Write},os::windows::fs::OpenOptionsExt,path::PathBuf,process::Command};
use windows::Win32::Security::Cryptography::*;

pub enum Answer { Newest(Release), Nothing, Silence }

pub fn memory_file() -> PathBuf { crate::app::file("lize-update.json") }

fn staging() -> PathBuf { crate::app::file("lize-updates") }

pub fn clean() {
    let Ok(items) = fs::read_dir(staging()) else { return };
    for item in items.flatten() {
        let name = item.file_name();
        let Some(s) = name.to_str().and_then(|s| s.strip_prefix("LizeSetup-")).and_then(|s|s.strip_suffix(".exe")) else {continue};
        if let Some((version,pid)) = s.split_once('-') {
            if Version::parse(version).is_some_and(|v|v<=Version::own()) && pid.parse::<u32>().is_ok() {
                let _ = fs::remove_file(item.path());
            }
        }
    }
}

fn latest() -> Result<Release,String> {
    let reply = web::get(&format!("https://api.github.com/repos/{REPO}/releases/latest")).map_err(|e|e.to_string())?;
    release::read(&reply).ok_or_else(||"配布情報を確認できません。".into())
}
pub fn look(link:&Link) {
    let link = link.clone();
    thread("update", move || link.send(Msg::Release(match latest() {
        Ok(r) if r.version >= Version::own() => Answer::Newest(r),
        Ok(_) => Answer::Nothing,
        Err(_) => Answer::Silence
    })));
}

fn signed(v:Version,sum:&str,size:u64,sig:&[u8])->bool {
    if sig.len()!=64 || sum.len()!=64 || !(1..=release::LARGEST).contains(&size) {return false}
    let message = format!("Smooth-LIZE/v{v}\n{sum}\n{size}\n");
    let mut hash=[0u8;32];
    let mut key=BCRYPT_KEY_HANDLE::default();
    unsafe {
        if BCryptHash(BCRYPT_SHA256_ALG_HANDLE,None,message.as_bytes(),&mut hash).is_err() ||
           BCryptImportKeyPair(BCRYPT_ECDSA_P256_ALG_HANDLE,None,BCRYPT_ECCPUBLIC_BLOB,&mut key,include_bytes!("release-public.bin"),0).is_err() {
            return false
        }
        let valid=BCryptVerifySignature(key,None,&hash,sig,BCRYPT_FLAGS(0)).is_ok();
        let _=BCryptDestroyKey(key);
        valid
    }
}

fn download(r:&Release,mut progress:impl FnMut(f32))->Result<Vec<u8>,String>{
    let sig=web::fetch(&format!("{}.sig",r.url),64,|_|{}).map_err(|e|e.to_string())?;
    if !signed(r.version,&r.sum,r.size,&sig) { return Err("更新用の署名が正しくありません。".into()); }
    let mut last=0;
    let bytes=web::fetch(&r.url,r.size as usize,|n|{
        let pct=94*n/r.size as usize;
        if pct>last {last=pct;progress(pct as f32/100.0);}
    }).map_err(|e|e.to_string())?;
    progress(0.97);
    if r.size!=bytes.len() as u64 || sha256(&bytes)!=r.sum {return Err("更新ファイルの整合性を確認できません。".into())}
    Ok(bytes)
}

/// Diagnostics never execute or install the file.
pub fn verify_latest()->Result<Version,String>{
    let r=latest()?;
    download(&r, |_|{})?;
    Ok(r.version)
}
pub fn verify_file(path:&str)->Result<Version,String>{
    let bytes=fs::read(path).map_err(|e|e.to_string())?;
    let sig=fs::read(format!("{path}.sig")).map_err(|e|e.to_string())?;
    let v=Version::own();
    signed(v,&sha256(&bytes),bytes.len() as u64,&sig).then_some(v).ok_or_else(||"署名が一致しません。".into())
}

fn stage(r:&Release,link:&Link)->Result<(),String>{
    if r.version<=Version::own(){return Err("このバージョンは更新対象外です。".into())}
    let bytes=download(r,|v|link.send(Msg::Fetched(v)))?;
    let pid=std::process::id();
    let dir=staging();
    let path=dir.join(format!("LizeSetup-{}-{pid}.exe",r.version));
    let start=||->std::io::Result<()>{
        fs::create_dir_all(&dir)?;
        let mut f=fs::OpenOptions::new().create_new(true).write(true).open(&path)?;
        f.write_all(&bytes)?;
        f.sync_all()?;
        drop(f);
        // Verify again under a read-only share lock through process creation.
        let mut guard=fs::OpenOptions::new().read(true).share_mode(1).open(&path)?;
        let mut b=Vec::new();
        (&mut guard).take(r.size+1).read_to_end(&mut b)?;
        if b!=bytes {return Err(std::io::Error::other("更新ファイルが変更されました。"))}
        Command::new(&path).current_dir(&dir).arg("--update-from").arg(pid.to_string()).spawn()?;
        Ok(())
    };
    start().map_err(|e|{let _=fs::remove_file(&path); e.to_string()})
}
pub fn fetch(link:&Link,r:Release,trial:bool){
    let link=link.clone();
    thread("update-install",move||{
        let result=if trial {Err("お試しモードを終了し、通常起動してから更新してください。".into())} else {stage(&r,&link)};
        link.send(Msg::Updated(result));
    });
}

#[test]
fn reject_untrusted(){
    let sum=sha256(b"sample");
    assert!(!signed(Version::own(),&sum,6,&[]));
    assert!(!signed(Version::own(),&sum,6,&[0;64]));
}
